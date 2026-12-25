using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;

namespace Youling.Gateway.Validation;

/// <summary>
/// 对话输出只允许 replyText。任何动作、工具调用、能力开关、记忆写入或设置字段
/// 都因未知字段被拒绝，而且网关自身也没有执行这些动作的出口。
/// </summary>
public static class StructuredOutputValidator
{
    public static bool TryValidateDialogue(
        string structuredJson,
        int maximumCharacters,
        string? streamedText,
        out GatewayStructuredOutput? output,
        out GatewayProblem? error)
    {
        output = null;
        if (string.IsNullOrWhiteSpace(structuredJson)
            || structuredJson.Length > GatewayProtocol.MaximumOutputCharacters * 6)
        {
            error = new("provider_output_invalid", "Provider output is empty or too large.");
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(
                structuredJson,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                    MaxDepth = 4
                });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = Invalid();
                return false;
            }

            string? replyText = null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name != "replyText"
                    || replyText is not null
                    || property.Value.ValueKind != JsonValueKind.String)
                {
                    error = Invalid();
                    return false;
                }

                replyText = property.Value.GetString();
            }

            if (string.IsNullOrWhiteSpace(replyText)
                || replyText.Length > maximumCharacters
                || replyText.Contains('\0'))
            {
                error = Invalid();
                return false;
            }

            if (streamedText is not null
                && !string.Equals(streamedText, replyText, StringComparison.Ordinal))
            {
                error = new(
                    "provider_stream_mismatch",
                    "Provider streamed text does not match its final structured output.");
                return false;
            }

            output = new GatewayStructuredOutput(replyText);
            error = null;
            return true;
        }
        catch (JsonException)
        {
            error = Invalid();
            return false;
        }

        static GatewayProblem Invalid() =>
            new(
                "provider_output_invalid",
                "Provider output does not satisfy dialogue.v1.");
    }
}
