using System.Text.Json.Serialization;

namespace Youling.Gateway.Protocol;

public static class GatewayProtocol
{
    public const int CurrentVersion = 1;
    public const int MaximumInputCharacters = 128 * 1024;
    public const int MaximumOutputCharacters = 64 * 1024;
    public const int MaximumInputParts = 32;
    public const int MaximumRequestBytes = 1024 * 1024;
    public const int MaximumBinaryPartBytes = 512 * 1024;
    public const string DialogueOutputContract = "dialogue.v1";
}

public enum GatewayTaskKind
{
    Dialogue,
    Multimodal,
    SpeechRecognition,
    SpeechSynthesis,
    Image,
    Safety
}

public sealed record DeviceTokenRequest(
    int ProtocolVersion,
    string DeviceId,
    long UnixTimeSeconds,
    string Nonce,
    string Proof);

public sealed record DeviceTokenResponse(
    int ProtocolVersion,
    string AccessToken,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<string> Scopes);

public sealed record GatewayInputPart(
    string Kind,
    string? Text,
    string? MediaType,
    string? Base64Data);

public sealed record GatewayTaskRequest(
    int ProtocolVersion,
    Guid RequestId,
    string Route,
    GatewayTaskKind Task,
    string OutputContract,
    int MaxOutputCharacters,
    IReadOnlyList<GatewayInputPart> Input,
    string? CompanionName = null);

public enum GatewayStreamEventType
{
    TextDelta,
    Completed,
    Error
}

public sealed record GatewayStreamError(
    string Code,
    bool Retryable);

public sealed record GatewayStreamEvent(
    int ProtocolVersion,
    Guid RequestId,
    long Sequence,
    GatewayStreamEventType Type,
    string? TextDelta,
    GatewayStructuredOutput? StructuredOutput,
    GatewayStreamError? Error);

public sealed record GatewayStructuredOutput(
    string ReplyText);

public sealed record ModelRouteManifest(
    string Route,
    string AdapterId,
    string ModelId,
    string ModelVersion,
    string PromptId,
    string PromptVersion,
    string OutputContract,
    IReadOnlyList<GatewayTaskKind> Tasks);

public sealed record GatewayManifest(
    int ProtocolVersion,
    string ManifestVersion,
    IReadOnlyList<ModelRouteManifest> Routes);

public sealed record GatewayHealthResponse(
    string Service,
    string Status,
    int ProtocolVersion,
    bool AuthenticationConfigured,
    int RouteCount);

public sealed record GatewayProblem(string Code, string Message);

public enum GatewayTokenFailure
{
    None,
    InvalidRequest,
    AuthenticationFailed,
    ReplayDetected,
    Expired,
    ScopeDenied,
    NotConfigured
}

public sealed record DeviceTokenIssueResult(
    GatewayTokenFailure Failure,
    DeviceTokenResponse? Token);

public sealed record AuthenticatedDevice(
    string DeviceId,
    string TokenId,
    IReadOnlySet<string> Scopes,
    DateTimeOffset ExpiresAt);

public sealed record GatewayTokenValidation(
    GatewayTokenFailure Failure,
    AuthenticatedDevice? Device);

[JsonSerializable(typeof(DeviceTokenRequest))]
[JsonSerializable(typeof(DeviceTokenResponse))]
[JsonSerializable(typeof(GatewayTaskRequest))]
[JsonSerializable(typeof(GatewayStreamEvent))]
[JsonSerializable(typeof(GatewayManifest))]
[JsonSerializable(typeof(GatewayHealthResponse))]
[JsonSerializable(typeof(GatewayProblem))]
[JsonSerializable(typeof(GatewayStructuredOutput))]
internal sealed partial class GatewayJsonContext : JsonSerializerContext;
