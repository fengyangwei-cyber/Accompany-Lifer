namespace Youling.Infrastructure.Windows.UiAutomation;

public interface IUiAutomationProbeEngine
{
    UiAutomationProbeResponse Probe(UiAutomationProbeRequest request);
}

public static class UiAutomationProbeWorkerHost
{
    public static async Task RunOnceAsync(
        Stream input,
        Stream output,
        IUiAutomationProbeEngine engine,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(engine);

        UiAutomationProbeRequest? request;
        try
        {
            request = await UiAutomationProbeFraming
                .ReadRequestAsync(input, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or System.Text.Json.JsonException)
        {
            return;
        }

        if (request is null)
        {
            return;
        }

        UiAutomationProbeResponse response;
        if (request.ProtocolVersion != UiAutomationProbeProtocol.CurrentVersion
            || request.RequestId == Guid.Empty
            || request.WindowHandle == 0
            || request.Limits is null
            || !request.Limits.IsValid)
        {
            response = new(
                UiAutomationProbeProtocol.CurrentVersion,
                request.RequestId,
                UiAutomationProbeStatus.InvalidRequest,
                [],
                ContainsPasswordField: false,
                Truncated: false,
                "invalid_request");
        }
        else
        {
            try
            {
                response = engine.Probe(request);
            }
            catch
            {
                response = new(
                    UiAutomationProbeProtocol.CurrentVersion,
                    request.RequestId,
                    UiAutomationProbeStatus.Unavailable,
                    [],
                    ContainsPasswordField: true,
                    Truncated: false,
                    "probe_unavailable");
            }
        }

        await UiAutomationProbeFraming
            .WriteResponseAsync(output, response, cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task RunAsync(
        Stream input,
        Stream output,
        IUiAutomationProbeEngine engine,
        CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var before = input.CanSeek ? input.Position : -1;
            await RunOnceAsync(input, output, engine, cancellationToken).ConfigureAwait(false);
            if (input.CanSeek && input.Position == before)
            {
                return;
            }

            if (!input.CanSeek)
            {
                // 生产客户端一次只发一个请求并关闭标准输入；进程随后正常退出。
                return;
            }
        }
    }
}
