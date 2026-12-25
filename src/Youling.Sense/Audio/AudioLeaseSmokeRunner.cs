using Youling.Contracts.Capabilities;
using Youling.Infrastructure.Windows.Audio;
using Youling.Sense.Capabilities;
using Youling.Sense.Capture;

namespace Youling.Sense.Audio;

public sealed record AudioLeaseSmokeResult(
    AudioProcessingStatus Processing,
    int LeasesRevoked,
    int RemainingActiveLeases);

/// <summary>
/// 由用户显式启动的短时硬件冒烟。只记录聚合帧计数和原生错误，
/// 不保存、记录或上传任何音频；无论成功或失败都会撤销已授予的租约。
/// </summary>
public static class AudioLeaseSmokeRunner
{
    public static async ValueTask<AudioLeaseSmokeResult> RunAsync(
        CapabilityLeaseCoordinator coordinator,
        IAudioProcessingPipeline pipeline,
        TimeSpan? duration = null,
        SystemAudioCaptureScope? systemAudioScope = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(pipeline);
        var captureDuration = duration ?? TimeSpan.FromMilliseconds(1500);
        if (captureDuration <= TimeSpan.Zero || captureDuration > TimeSpan.FromSeconds(3))
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        var now = DateTimeOffset.UtcNow;
        var microphoneLease = new SensorLease(
            Guid.NewGuid(),
            CapabilityKind.Microphone,
            now,
            now.AddSeconds(4),
            "b3-controlled-smoke-microphone");
        var systemLease = new SensorLease(
            Guid.NewGuid(),
            CapabilityKind.SystemAudio,
            now,
            now.AddSeconds(4),
            systemAudioScope?.Mode == SystemAudioCaptureMode.TargetProcessTree
                ? "b3-controlled-smoke-target-process-loopback"
                : "b3-controlled-smoke-device-loopback");
        var selectedSystemAudioScope = systemAudioScope
            ?? new SystemAudioCaptureScope(
                SystemAudioCaptureMode.DeviceLoopback,
                TargetProcessId: null,
                AllowDeviceLoopbackFallback: false);
        var granted = new List<SensorLease>();
        var revoked = 0;

        try
        {
            var microphoneAck = await coordinator.HandleAsync(
                new CapabilityLeaseGrant(
                    CapabilityProtocol.CurrentVersion,
                    Guid.NewGuid(),
                    now,
                    microphoneLease),
                cancellationToken).ConfigureAwait(false);
            EnsureAccepted(microphoneAck, "microphone");
            granted.Add(microphoneLease);

            var systemAck = await coordinator.HandleAsync(
                new CapabilityLeaseGrant(
                    CapabilityProtocol.CurrentVersion,
                    Guid.NewGuid(),
                    now,
                    systemLease)
                {
                    SystemAudioScope = selectedSystemAudioScope
                },
                cancellationToken).ConfigureAwait(false);
            EnsureAccepted(systemAck, "system-audio device loopback");
            granted.Add(systemLease);

            using var referenceTone = new ControlledReferenceTone();
            referenceTone.Play();
            await Task.Delay(captureDuration, cancellationToken).ConfigureAwait(false);
            referenceTone.Stop();
            var processing = pipeline.Status;
            foreach (var lease in granted.AsEnumerable().Reverse())
            {
                var revokeAck = await coordinator.HandleAsync(
                    new CapabilityLeaseRevoke(
                        CapabilityProtocol.CurrentVersion,
                        Guid.NewGuid(),
                        DateTimeOffset.UtcNow,
                        lease.LeaseId,
                        lease.Capability,
                        "b3-controlled-smoke-complete"),
                    CancellationToken.None).ConfigureAwait(false);
                if (revokeAck.Result is CapabilityLeaseResult.Revoked
                    or CapabilityLeaseResult.AlreadyStopped)
                {
                    revoked++;
                }
                else
                {
                    throw new InvalidOperationException(
                        $"Could not stop {lease.Capability}: {revokeAck.Result}.");
                }
            }

            granted.Clear();
            return new AudioLeaseSmokeResult(
                processing,
                revoked,
                coordinator.ActiveLeaseCount);
        }
        finally
        {
            foreach (var lease in granted.AsEnumerable().Reverse())
            {
                await coordinator.HandleAsync(
                    new CapabilityLeaseRevoke(
                        CapabilityProtocol.CurrentVersion,
                        Guid.NewGuid(),
                        DateTimeOffset.UtcNow,
                        lease.LeaseId,
                        lease.Capability,
                        "b3-controlled-smoke-cleanup"),
                    CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static void EnsureAccepted(
        CapabilityLeaseAcknowledgement acknowledgement,
        string description)
    {
        if (acknowledgement.Result != CapabilityLeaseResult.Accepted)
        {
            throw new InvalidOperationException(
                $"Could not start {description}: {acknowledgement.Result}.");
        }
    }
}
