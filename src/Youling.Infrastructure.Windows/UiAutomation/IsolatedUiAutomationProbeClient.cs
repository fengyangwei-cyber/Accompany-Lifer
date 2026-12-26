namespace Youling.Infrastructure.Windows.UiAutomation;

/// <summary>
/// 每次探测使用独立工作进程；成功、异常、超时或取消后都终止并回收该进程。
/// 第三方 UIA 提供程序卡住时不会占用 Sense 主进程。
/// </summary>
public sealed class IsolatedUiAutomationProbeClient : IUiAutomationProbeClient
{
    private readonly UiAutomationWorkerLaunchOptions _launchOptions;
    private readonly IUiAutomationWorkerProcessFactory _processFactory;
    private readonly TimeSpan _timeout;
    private readonly Func<Guid> _requestIdFactory;

    public IsolatedUiAutomationProbeClient(
        UiAutomationWorkerLaunchOptions launchOptions,
        TimeSpan? timeout = null,
        IUiAutomationWorkerProcessFactory? processFactory = null,
        Func<Guid>? requestIdFactory = null)
    {
        _launchOptions = launchOptions
            ?? throw new ArgumentNullException(nameof(launchOptions));
        _processFactory = processFactory ?? new WindowsUiAutomationWorkerProcessFactory();
        _requestIdFactory = requestIdFactory ?? Guid.NewGuid;
        // 每个请求都会启动一次隔离工作进程；冷启动高峰时 2 秒容易把普通应用误判成检查超时。
        _timeout = timeout ?? TimeSpan.FromSeconds(3);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromSeconds(15))
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }
    }

    public async ValueTask<UiAutomationProbeResponse> ProbeAsync(
        nint windowHandle,
        UiAutomationLimits? limits = null,
        CancellationToken cancellationToken = default)
    {
        var selectedLimits = limits ?? new UiAutomationLimits();
        var request = new UiAutomationProbeRequest(
            UiAutomationProbeProtocol.CurrentVersion,
            _requestIdFactory(),
            unchecked((ulong)windowHandle.ToInt64()),
            selectedLimits);
        if (windowHandle == 0 || !selectedLimits.IsValid)
        {
            return Failure(request, UiAutomationProbeStatus.InvalidRequest, "invalid_request");
        }

        IUiAutomationWorkerProcess? process = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            process = _processFactory.Start(_launchOptions);
            await UiAutomationProbeFraming
                .WriteRequestAsync(process.StandardInput, request, timeout.Token)
                .ConfigureAwait(false);
            await process.StandardInput.DisposeAsync().ConfigureAwait(false);
            var response = await UiAutomationProbeFraming
                .ReadResponseAsync(process.StandardOutput, timeout.Token)
                .ConfigureAwait(false);
            if (response is null
                || response.ProtocolVersion != UiAutomationProbeProtocol.CurrentVersion
                || response.RequestId != request.RequestId)
            {
                return Failure(request, UiAutomationProbeStatus.Unavailable, "worker_eof");
            }

            if (!IsBoundedResponse(response, request.Limits))
            {
                return Failure(
                    request,
                    UiAutomationProbeStatus.Unavailable,
                    "worker_response_invalid");
            }

            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Failure(request, UiAutomationProbeStatus.TimedOut, "worker_timeout");
        }
        catch
        {
            return process is null
                ? Failure(request, UiAutomationProbeStatus.WorkerStartFailed, "worker_start_failed")
                : Failure(request, UiAutomationProbeStatus.Unavailable, "worker_failed");
        }
        finally
        {
            if (process is not null)
            {
                process.KillEntireTree();
                try
                {
                    using var exitTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    await process.WaitForExitAsync(exitTimeout.Token).ConfigureAwait(false);
                }
                catch
                {
                    // 进程卡在内核态时 Dispose 仍是最后清理边界。
                }

                await process.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static UiAutomationProbeResponse Failure(
        UiAutomationProbeRequest request,
        UiAutomationProbeStatus status,
        string errorCode) =>
        new(
            UiAutomationProbeProtocol.CurrentVersion,
            request.RequestId,
            status,
            [],
            ContainsPasswordField: true,
            Truncated: false,
            errorCode);

    private static bool IsBoundedResponse(
        UiAutomationProbeResponse response,
        UiAutomationLimits limits)
    {
        if (!Enum.IsDefined(response.Status)
            || response.Controls is null)
        {
            return false;
        }

        if (response.Status != UiAutomationProbeStatus.Ok)
        {
            return response.Controls.Count == 0;
        }

        return response.Controls.Count <= limits.MaximumNodes
            && response.Controls.All(control =>
                control is not null
                && control.Depth >= 0
                && control.Depth <= limits.MaximumDepth
                && !string.IsNullOrWhiteSpace(control.ControlType)
                && control.ControlType.Length <= 20
                && (control.ClassName is null || control.ClassName.Length <= 64)
                && (control.FrameworkId is null || control.FrameworkId.Length <= 32)
                && (!control.IsPassword
                    || control.ClassName is null && control.FrameworkId is null));
    }
}
