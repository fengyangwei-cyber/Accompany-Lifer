using Youling.Gateway.Providers;
using Youling.Gateway.Protocol;

namespace Youling.Gateway.Routing;

public sealed class GatewayRuntimeOptions
{
    public const string SectionName = "Gateway:Runtime";

    public string ManifestVersion { get; set; } = "manifest.v1";
    public int RequestTimeoutMilliseconds { get; set; } = 30_000;
    public int MaximumAttempts { get; set; } = 2;
    public int CircuitFailureThreshold { get; set; } = 3;
    public int CircuitOpenSeconds { get; set; } = 30;
    public int MaximumConcurrentRequestsPerDevice { get; set; } = 2;
    public int MaximumRequestsPerMinutePerDevice { get; set; } = 30;
    public int MaximumOutputUnitsPerMinutePerDevice { get; set; } = 200;
    public List<GatewayRouteOptions> Routes { get; set; } = [];

    public bool IsValid =>
        !string.IsNullOrWhiteSpace(ManifestVersion)
        && ManifestVersion.Length <= 64
        && RequestTimeoutMilliseconds is >= 100 and <= 120_000
        && MaximumAttempts is >= 1 and <= 3
        && CircuitFailureThreshold is >= 1 and <= 20
        && CircuitOpenSeconds is >= 1 and <= 600
        && MaximumConcurrentRequestsPerDevice is >= 1 and <= 32
        && MaximumRequestsPerMinutePerDevice is >= 1 and <= 1000
        && MaximumOutputUnitsPerMinutePerDevice is >= 1 and <= 10_000
        && Routes.All(route => route.IsValid);
}

public sealed class GatewayRouteOptions
{
    public string Route { get; set; } = string.Empty;
    public string AdapterId { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public string ModelVersion { get; set; } = string.Empty;
    public string PromptId { get; set; } = string.Empty;
    public string PromptVersion { get; set; } = string.Empty;
    public string OutputContract { get; set; } = GatewayProtocol.DialogueOutputContract;
    public List<GatewayTaskKind> Tasks { get; set; } = [];
    public bool Enabled { get; set; } = true;

    public bool IsValid =>
        IsSafeIdentifier(Route)
        && IsSafeIdentifier(AdapterId)
        && IsSafeIdentifier(ModelId)
        && IsSafeIdentifier(ModelVersion)
        && IsSafeIdentifier(PromptId)
        && IsSafeIdentifier(PromptVersion)
        && OutputContract == GatewayProtocol.DialogueOutputContract
        && Tasks.Count > 0
        && Tasks.Distinct().Count() == Tasks.Count;

    private static bool IsSafeIdentifier(string value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= 96
        && value.All(character =>
            char.IsAsciiLetterOrDigit(character)
            || character is '-' or '_' or '.' or ':');
}

public sealed record ResolvedProviderRoute(
    GatewayRouteOptions Configuration,
    IModelProviderAdapter Adapter);
