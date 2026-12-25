using System.Reflection;
using Youling.Infrastructure.Windows.UiAutomation;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class B2UiAutomationIsolationTests
{
    [Fact]
    public async Task Worker_ReturnsBoundedStructuredSummary()
    {
        var request = CreateRequest();
        var engine = new FakeProbeEngine(requestId => new UiAutomationProbeResponse(
            UiAutomationProbeProtocol.CurrentVersion,
            requestId,
            UiAutomationProbeStatus.Ok,
            [
                new UiControlSummary(
                    Depth: 0,
                    "window",
                    "Notepad",
                    "Win32",
                    new UiAutomationBounds(0, 0, 800, 600),
                    IsEnabled: true,
                    IsKeyboardFocusable: false,
                    HasKeyboardFocus: false,
                    IsPassword: false),
                new UiControlSummary(
                    Depth: 1,
                    "edit",
                    ClassName: null,
                    FrameworkId: null,
                    new UiAutomationBounds(10, 10, 200, 24),
                    IsEnabled: true,
                    IsKeyboardFocusable: true,
                    HasKeyboardFocus: true,
                    IsPassword: true)
            ],
            ContainsPasswordField: true,
            Truncated: false,
            ErrorCode: null));
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        await UiAutomationProbeFraming.WriteRequestAsync(
            input,
            request,
            CancellationToken.None);
        input.Position = 0;

        await UiAutomationProbeWorkerHost.RunOnceAsync(
            input,
            output,
            engine);
        output.Position = 0;
        var response = await UiAutomationProbeFraming.ReadResponseAsync(
            output,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Equal(UiAutomationProbeStatus.Ok, response.Status);
        Assert.True(response.ContainsPasswordField);
        Assert.Equal(2, response.Controls.Count);
        Assert.True(response.Controls[1].IsPassword);
        Assert.Null(response.Controls[1].ClassName);
        Assert.Null(response.Controls[1].FrameworkId);
        Assert.Equal(1, engine.Calls);
    }

    [Fact]
    public async Task Worker_RejectsInvalidLimitsWithoutCallingEngine()
    {
        var request = CreateRequest() with
        {
            Limits = new UiAutomationLimits(
                MaximumDepth: UiAutomationProbeProtocol.MaximumDepth + 1,
                MaximumNodes: 200)
        };
        var engine = new FakeProbeEngine(_ => throw new InvalidOperationException("must not run"));
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        await UiAutomationProbeFraming.WriteRequestAsync(
            input,
            request,
            CancellationToken.None);
        input.Position = 0;

        await UiAutomationProbeWorkerHost.RunOnceAsync(input, output, engine);
        output.Position = 0;
        var response = await UiAutomationProbeFraming.ReadResponseAsync(
            output,
            CancellationToken.None);

        Assert.Equal(UiAutomationProbeStatus.InvalidRequest, response?.Status);
        Assert.Equal(0, engine.Calls);
    }

    [Fact]
    public async Task Client_ReturnsResponse_AndAlwaysKillsOneShotWorker()
    {
        var requestId = Guid.NewGuid();
        var response = new UiAutomationProbeResponse(
            UiAutomationProbeProtocol.CurrentVersion,
            requestId,
            UiAutomationProbeStatus.Ok,
            [],
            ContainsPasswordField: false,
            Truncated: false,
            ErrorCode: null);
        using var output = new MemoryStream();
        await UiAutomationProbeFraming.WriteResponseAsync(
            output,
            response,
            CancellationToken.None);
        output.Position = 0;
        var factory = new FakeUiAutomationWorkerProcessFactory(
            () => new FakeUiAutomationWorkerProcess(output));
        var client = new IsolatedUiAutomationProbeClient(
            new("fake-worker", []),
            TimeSpan.FromSeconds(1),
            factory,
            requestIdFactory: () => requestId);

        var actual = await client.ProbeAsync(new nint(123));

        Assert.Equal(UiAutomationProbeStatus.Ok, actual.Status);
        Assert.True(factory.Process?.KillCalled);
        Assert.True(factory.Process?.WaitCalled);
        Assert.True(factory.Process?.Disposed);
    }

    [Fact]
    public async Task Client_TerminatesHangingWorker_AndReturnsTimedOut()
    {
        var factory = new FakeUiAutomationWorkerProcessFactory(
            () => new FakeUiAutomationWorkerProcess(new BlockingWorkerOutputStream()));
        var client = new IsolatedUiAutomationProbeClient(
            new("fake-worker", []),
            TimeSpan.FromMilliseconds(30),
            factory);

        var response = await client.ProbeAsync(new nint(123));

        Assert.Equal(UiAutomationProbeStatus.TimedOut, response.Status);
        Assert.Equal("worker_timeout", response.ErrorCode);
        Assert.True(response.ContainsPasswordField);
        Assert.True(factory.Process?.KillCalled);
    }

    [Fact]
    public async Task Client_FailsClosed_WhenWorkerExceedsRequestedNodeLimit()
    {
        var requestId = Guid.NewGuid();
        var response = new UiAutomationProbeResponse(
            UiAutomationProbeProtocol.CurrentVersion,
            requestId,
            UiAutomationProbeStatus.Ok,
            [
                CreateControl(depth: 0),
                CreateControl(depth: 1)
            ],
            ContainsPasswordField: false,
            Truncated: false,
            ErrorCode: null);
        using var output = new MemoryStream();
        await UiAutomationProbeFraming.WriteResponseAsync(
            output,
            response,
            CancellationToken.None);
        output.Position = 0;
        var factory = new FakeUiAutomationWorkerProcessFactory(
            () => new FakeUiAutomationWorkerProcess(output));
        var client = new IsolatedUiAutomationProbeClient(
            new("fake-worker", []),
            TimeSpan.FromSeconds(1),
            factory,
            requestIdFactory: () => requestId);

        var actual = await client.ProbeAsync(
            new nint(123),
            new UiAutomationLimits(MaximumDepth: 1, MaximumNodes: 1));

        Assert.Equal(UiAutomationProbeStatus.Unavailable, actual.Status);
        Assert.Equal("worker_response_invalid", actual.ErrorCode);
        Assert.True(actual.ContainsPasswordField);
    }

    [Fact]
    public async Task Client_CancellationKillsWorker_AndPropagatesCancellation()
    {
        var factory = new FakeUiAutomationWorkerProcessFactory(
            () => new FakeUiAutomationWorkerProcess(new BlockingWorkerOutputStream()));
        var client = new IsolatedUiAutomationProbeClient(
            new("fake-worker", []),
            TimeSpan.FromSeconds(2),
            factory);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await client.ProbeAsync(
                new nint(123),
                cancellationToken: cancellation.Token));

        Assert.True(factory.Process?.KillCalled);
    }

    [Fact]
    public async Task Client_RealUnresponsiveChild_IsTerminatedWithinTimeoutBound()
    {
        var client = new IsolatedUiAutomationProbeClient(
            new(
                "cmd.exe",
                ["/d", "/c", "ping -n 30 127.0.0.1 >nul"]),
            TimeSpan.FromMilliseconds(50));
        var started = System.Diagnostics.Stopwatch.StartNew();

        var response = await client.ProbeAsync(new nint(123));

        started.Stop();
        Assert.Equal(UiAutomationProbeStatus.TimedOut, response.Status);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void SummaryContract_HasNoTextNameValueOrAutomationIdProperties()
    {
        var properties = typeof(UiControlSummary)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.DoesNotContain("Name", properties);
        Assert.DoesNotContain("Value", properties);
        Assert.DoesNotContain("Text", properties);
        Assert.DoesNotContain("WindowTitle", properties);
        Assert.DoesNotContain("AutomationId", properties);
    }

    private static UiAutomationProbeRequest CreateRequest() =>
        new(
            UiAutomationProbeProtocol.CurrentVersion,
            Guid.NewGuid(),
            WindowHandle: 123,
            new UiAutomationLimits(MaximumDepth: 4, MaximumNodes: 50));

    private static UiControlSummary CreateControl(int depth) =>
        new(
            depth,
            "pane",
            ClassName: null,
            FrameworkId: null,
            new UiAutomationBounds(0, 0, 10, 10),
            IsEnabled: true,
            IsKeyboardFocusable: false,
            HasKeyboardFocus: false,
            IsPassword: false);

    private sealed class FakeProbeEngine(
        Func<Guid, UiAutomationProbeResponse> responseFactory) : IUiAutomationProbeEngine
    {
        public int Calls { get; private set; }

        public UiAutomationProbeResponse Probe(UiAutomationProbeRequest request)
        {
            Calls++;
            return responseFactory(request.RequestId);
        }
    }
}
