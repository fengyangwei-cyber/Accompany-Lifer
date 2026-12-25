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
