using System.Diagnostics;

namespace Youling.Guard.Supervision;

public enum ProcessSupervisionResult
{
    TargetExited,
    ForceStoppedAfterHealthFailure,
    ForceStopFailed,
    Cancelled
}

/// <summary>
/// 监督一个 Sense 进程：健康探针连续失败后强制终止目标进程树。
/// 目标退出、探针失败或强制终止都只影响目标，不采集、不渲染、不调用模型。
/// </summary>
public sealed class SenseProcessMonitor(
    SenseProcessSupervisor supervisor,
    TimeSpan? probeInterval = null,
    TimeSpan? probeTimeout = null,
    int maximumConsecutiveFailures = 3)
{
    private readonly SenseProcessSupervisor _supervisor =
        supervisor ?? throw new ArgumentNullException(nameof(supervisor));
    private readonly TimeSpan _probeInterval =
        ValidatePositive(probeInterval ?? TimeSpan.FromSeconds(1), nameof(probeInterval));
    private readonly TimeSpan _probeTimeout =
        ValidatePositive(probeTimeout ?? TimeSpan.FromSeconds(1), nameof(probeTimeout));
    private readonly int _maximumConsecutiveFailures =
        maximumConsecutiveFailures > 0
            ? maximumConsecutiveFailures
            : throw new ArgumentOutOfRangeException(nameof(maximumConsecutiveFailures));

    public async ValueTask<ProcessSupervisionResult> RunAsync(
        Process process,
        Func<CancellationToken, ValueTask<bool>> isResponsiveAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(isResponsiveAsync);
        var consecutiveFailures = 0;

        while (true)
        {
            try
            {
                await Task.Delay(_probeInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return ProcessSupervisionResult.Cancelled;
            }

            if (process.HasExited)
            {
                return ProcessSupervisionResult.TargetExited;
            }

            var responsive = false;
            using (var probeTimeout =
                   CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                probeTimeout.CancelAfter(_probeTimeout);
                try
                {
                    responsive = await isResponsiveAsync(probeTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return ProcessSupervisionResult.Cancelled;
                }
                catch
                {
                    responsive = false;
                }
            }

            consecutiveFailures = responsive ? 0 : consecutiveFailures + 1;
            if (consecutiveFailures < _maximumConsecutiveFailures)
            {
                continue;
            }

            var stopResult = await _supervisor
                .ForceStopAsync(process, cancellationToken)
                .ConfigureAwait(false);
            return stopResult == ForceStopResult.Failed
                ? ProcessSupervisionResult.ForceStopFailed
                : ProcessSupervisionResult.ForceStoppedAfterHealthFailure;
        }
    }

    private static TimeSpan ValidatePositive(TimeSpan value, string parameterName) =>
        value > TimeSpan.Zero && value <= TimeSpan.FromMinutes(1)
            ? value
            : throw new ArgumentOutOfRangeException(parameterName);
}
