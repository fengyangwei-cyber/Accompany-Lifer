namespace Youling.Gateway.Security;

public sealed class GatewaySecurityOptions
{
    public const string SectionName = "Gateway:Security";

    public string TokenSigningKey { get; set; } = string.Empty;
    public int TokenLifetimeSeconds { get; set; } = 600;
    public int RequestClockSkewSeconds { get; set; } = 30;
    public Dictionary<string, GatewayDeviceOptions> Devices { get; set; } = [];

    public bool IsConfigured =>
        TokenSigningKey.Length >= 32
        && TokenLifetimeSeconds is >= 60 and <= 900
        && RequestClockSkewSeconds is >= 5 and <= 120
        && Devices.Count > 0
        && Devices.Values.All(device =>
            device.Secret.Length >= 32
            && device.Scopes.Count > 0
            && device.Scopes.All(scope =>
                scope is GatewayScopes.TaskExecute or GatewayScopes.ManifestRead));
}

public sealed class GatewayDeviceOptions
{
    public string Secret { get; set; } = string.Empty;
    public List<string> Scopes { get; set; } = [];
}

public static class GatewayScopes
{
    public const string TaskExecute = "tasks.execute";
    public const string ManifestRead = "manifest.read";
}

public interface IGatewayClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemGatewayClock : IGatewayClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
