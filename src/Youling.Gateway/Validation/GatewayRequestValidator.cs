using Youling.Gateway.Protocol;

namespace Youling.Gateway.Validation;

public static class GatewayRequestValidator
{
    public static GatewayProblem? Validate(GatewayTaskRequest? request)
    {
        if (request is null)
        {
            return Problem("invalid_request", "Request body is required.");
        }

        if (request.ProtocolVersion != GatewayProtocol.CurrentVersion)
        {
            return Problem("unsupported_protocol", "Protocol version is not supported.");
        }

        if (request.RequestId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.Route)
            || request.Route.Length > 96
            || !Enum.IsDefined(request.Task)
            || request.OutputContract != GatewayProtocol.DialogueOutputContract
            || request.MaxOutputCharacters is < 1 or > GatewayProtocol.MaximumOutputCharacters
            || request.CompanionName is { } name && (name.Length is < 1 or > 10 || !name.All(char.IsLetterOrDigit))
            || request.Input is null
            || request.Input.Count is < 1 or > GatewayProtocol.MaximumInputParts)
        {
            return Problem("invalid_request", "Request fields are outside the allowed contract.");
        }

        if (request.Task == GatewayTaskKind.Multimodal && request.Route == "vision")
        {
            if (request.Input.Count != 2 ||
                request.Input[0] is not { Kind: "text", Text.Length: > 0 and <= 1000, MediaType: null, Base64Data: null } ||
                request.Input[1] is not { Kind: "image", MediaType: "image/jpeg", Text: null, Base64Data: { Length: > 0 and <= 700000 } data })
                return Problem("invalid_image", "Expected a prompt and a bounded JPEG.");
            var buffer = new byte[GatewayProtocol.MaximumBinaryPartBytes];
            try
            {
                if (!Convert.TryFromBase64String(data, buffer, out var n) || n < 4 ||
                    buffer[0] != 255 || buffer[1] != 216 || buffer[n - 2] != 255 || buffer[n - 1] != 217)
                    return Problem("invalid_image", "Invalid image.");
                return null;
            }
            finally { Array.Clear(buffer); }
        }
        if (request.Task != GatewayTaskKind.Dialogue)
        {
            return Problem(
                "unsupported_task",
                "Only the dialogue.v1 task contract is enabled in this gateway slice.");
        }

        var totalTextCharacters = 0;
        foreach (var part in request.Input)
        {
            if (part is null
                || part.Kind != "text"
                || string.IsNullOrWhiteSpace(part.Text)
                || part.MediaType is not null
                || part.Base64Data is not null)
            {
                return Problem(
                    "invalid_input_part",
                    "Dialogue input parts must use the bounded text-only form.");
            }

            totalTextCharacters += part.Text.Length;
            if (totalTextCharacters > GatewayProtocol.MaximumInputCharacters)
            {
                return Problem("input_too_large", "Input exceeds the configured gateway limit.");
            }
        }

        return null;
    }

    public static GatewayProblem Problem(string code, string message) => new(code, message);
}
