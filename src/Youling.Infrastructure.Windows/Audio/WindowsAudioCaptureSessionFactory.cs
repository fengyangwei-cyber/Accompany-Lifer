using NAudio.CoreAudioApi;
using NAudio.Wave;
using Youling.Contracts.Capabilities;

namespace Youling.Infrastructure.Windows.Audio;

/// <summary>
/// 只在已授权能力开始时创建 WASAPI 会话。优先使用 Windows 目标进程回环，
/// 仅当结构化授权明确允许时才回退到默认渲染设备的受控回环。
/// </summary>
public sealed class WindowsAudioCaptureSessionFactory : IWindowsAudioCaptureSessionFactory
{
    private readonly IWindowsAudioBackend _backend;

    public WindowsAudioCaptureSessionFactory()
        : this(new WasapiAudioBackend())
    {
    }

    public WindowsAudioCaptureSessionFactory(Func<string?> microphoneId)
        : this(new WasapiAudioBackend(microphoneId)) { }

    internal WindowsAudioCaptureSessionFactory(IWindowsAudioBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public ValueTask<IWindowsAudioCaptureSession> CreateMicrophoneAsync(
        CancellationToken cancellationToken) =>
        _backend.CreateMicrophoneAsync(cancellationToken);

    public async ValueTask<IWindowsAudioCaptureSession> CreateSystemAudioAsync(
        SystemAudioCaptureScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.Mode == SystemAudioCaptureMode.DeviceLoopback)
        {
            return await _backend.CreateDeviceLoopbackAsync(cancellationToken).ConfigureAwait(false);
        }

        if (scope.Mode != SystemAudioCaptureMode.TargetProcessTree
            || scope.TargetProcessId is not > 0)
        {
            throw new ArgumentException("System-audio target-process scope is invalid.", nameof(scope));
        }

        try
        {
            return await _backend.CreateProcessLoopbackAsync(
                    scope.TargetProcessId.Value,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch when (scope.AllowDeviceLoopbackFallback
                    && !cancellationToken.IsCancellationRequested)
        {
            return await _backend.CreateDeviceLoopbackAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}

internal interface IWindowsAudioBackend
{
    ValueTask<IWindowsAudioCaptureSession> CreateMicrophoneAsync(
        CancellationToken cancellationToken);

    ValueTask<IWindowsAudioCaptureSession> CreateProcessLoopbackAsync(
        uint processId,
        CancellationToken cancellationToken);

    ValueTask<IWindowsAudioCaptureSession> CreateDeviceLoopbackAsync(
        CancellationToken cancellationToken);
}

internal sealed class WasapiAudioBackend(Func<string?>? microphoneId = null) : IWindowsAudioBackend
{
    public async ValueTask<IWindowsAudioCaptureSession> CreateMicrophoneAsync(
        CancellationToken cancellationToken)
    {
        EnsureWindows();
        cancellationToken.ThrowIfCancellationRequested();
        var id = microphoneId?.Invoke();
        var builder = new WasapiRecorderBuilder().WithSharedMode().WithBufferLength(60);
        using var devices = new MMDeviceEnumerator();
        using var selected = string.IsNullOrEmpty(id) ? null : devices.GetDevice(id);
        if (selected == null) builder.WithDefaultDeviceStreamRouting();
        else builder.WithDevice(selected);
        var recorder = await builder.BuildAsync().ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            await recorder.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }

        return new WindowsWasapiAudioCaptureSession(recorder);
    }

    public async ValueTask<IWindowsAudioCaptureSession> CreateProcessLoopbackAsync(
        uint processId,
        CancellationToken cancellationToken)
    {
        EnsureWindows();
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            throw new PlatformNotSupportedException(
                "Target-process loopback requires Windows 10 version 2004 or later.");
        }

        var recorder = await new WasapiRecorderBuilder()
            .WithSharedMode()
            .WithProcessLoopback(
                processId,
                ProcessLoopbackMode.IncludeTargetProcessTree)
            .WithBufferLength(100)
            .BuildAsync()
            .ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            await recorder.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }

        return new WindowsWasapiAudioCaptureSession(recorder);
    }

    public ValueTask<IWindowsAudioCaptureSession> CreateDeviceLoopbackAsync(
        CancellationToken cancellationToken)
    {
        EnsureWindows();
        cancellationToken.ThrowIfCancellationRequested();
        var recorder = new WasapiRecorderBuilder()
            .WithSharedMode()
            .WithLoopbackCapture()
            .WithBufferLength(100)
            .Build();
        return ValueTask.FromResult<IWindowsAudioCaptureSession>(
            new WindowsWasapiAudioCaptureSession(recorder));
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("WASAPI capture is supported on Windows only.");
        }
    }
}
