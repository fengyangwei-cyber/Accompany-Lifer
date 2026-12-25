using System.Diagnostics;

namespace Youling.Guard.Supervision;

public enum ForceStopResult
{
    ForceStopped,
    AlreadyExited,
    Failed
}

/// <summary>
/// B0 的进程强制停止原语。B1 接入受保护的本地 IPC 后，由监督器把该原语绑定到真实 Sense 进程。
/// 这里不抓取屏幕或音频、不调用模型，也不把进程命令行写入日志。
/// </summary>
public sealed class SenseProcessSupervisor(
    TimeSpan? exitWaitTimeout = null)
{
    private readonly TimeSpan _exitWaitTimeout =
        exitWaitTimeout ?? TimeSpan.FromSeconds(5);

    public async ValueTask<ForceStopResult> ForceStopAsync(
        Process process,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (_exitWaitTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(exitWaitTimeout));
        }

        if (process.HasExited)
        {
            return ForceStopResult.AlreadyExited;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            // 失败只报告类型，不记录可能含本机路径或命令行的异常文本。
            return process.HasExited ? ForceStopResult.AlreadyExited : ForceStopResult.Failed;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_exitWaitTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return ForceStopResult.ForceStopped;
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return process.HasExited
                ? ForceStopResult.ForceStopped
                : ForceStopResult.Failed;
        }
    }
}
