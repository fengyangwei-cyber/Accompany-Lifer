using NAudio.CoreAudioApi;

namespace Youling.Infrastructure.Windows.Audio;

/// <summary>
/// 仅在用户打开设备设置或开始采集时枚举活动端点；Sense 默认启动不调用它。
/// </summary>
public sealed class WindowsAudioDeviceCatalog : IWindowsAudioDeviceCatalog
{
    public IReadOnlyList<AudioEndpointInfo> GetActiveEndpoints()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        using var enumerator = new MMDeviceEnumerator();
        var defaultCaptureId = TryGetDefaultId(
            enumerator,
            DataFlow.Capture,
            Role.Multimedia);
        var defaultRenderId = TryGetDefaultId(
            enumerator,
            DataFlow.Render,
            Role.Multimedia);
        var endpoints = new List<AudioEndpointInfo>();

        foreach (var flow in new[] { DataFlow.Capture, DataFlow.Render })
        {
            using var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
            foreach (var device in devices)
            {
                endpoints.Add(
                    new AudioEndpointInfo(
                        device.ID,
                        device.FriendlyName,
                        flow == DataFlow.Capture
                            ? AudioEndpointDirection.Capture
                            : AudioEndpointDirection.Render,
                        string.Equals(device.ID, defaultCaptureId, StringComparison.OrdinalIgnoreCase),
                        string.Equals(device.ID, defaultRenderId, StringComparison.OrdinalIgnoreCase)));
            }
        }

        return endpoints;
    }

    private static string? TryGetDefaultId(
        MMDeviceEnumerator enumerator,
        DataFlow dataFlow,
        Role role)
    {
        try
        {
            using var device = enumerator.GetDefaultAudioEndpoint(dataFlow, role);
            return device.ID;
        }
        catch
        {
            return null;
        }
    }
}
