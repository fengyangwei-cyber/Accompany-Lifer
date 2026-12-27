using System.Runtime.CompilerServices;
using System.Text.Json;
using Youling.Gateway.Limits;
using Youling.Gateway.Protocol;
using Youling.Gateway.Providers;
using Youling.Gateway.Replay;
using Youling.Gateway.Routing;
using Youling.Sense.Tests.Fakes;

namespace Youling.Sense.Tests;

public sealed class B6GatewayExecutionTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Executor_StreamsText_ThenValidatedStructuredCompletion()
    {
        var context = CreateExecutionContext(
            replyText: "你好");

        var events = await CollectAsync(context.Service, context.Route, context.Invocation);

        Assert.Collection(
            events,
            first => Assert.Equal(ProviderExecutionEventType.TextDelta, first.Type),
            second => Assert.Equal(ProviderExecutionEventType.Completed, second.Type));
        var structured = JsonSerializer.Deserialize<GatewayStructuredOutput>(
            events[^1].ValidatedStructuredJson!,
            GatewayJson.Options);
        Assert.Equal("你好", structured?.ReplyText);
        Assert.Equal(1, context.Adapter.Calls);
    }

    [Fact]
    public async Task Executor_RejectsMalformedOrControlBearingProviderOutput()
    {
        var context = CreateExecutionContext();
        context.Adapter.Handler = (_, cancellationToken) =>
            GatewayTestResponses.FinalOnly(
                """{"replyText":"不要","capabilityCommand":"enableMicrophone"}""",
                cancellationToken);

        var events = await CollectAsync(context.Service, context.Route, context.Invocation);

        var error = Assert.Single(events);
        Assert.Equal(ProviderExecutionEventType.Error, error.Type);
        Assert.Equal("provider_output_invalid", error.Error?.Code);
        Assert.DoesNotContain(
            events,
            executionEvent => executionEvent.Type == ProviderExecutionEventType.Completed);
    }

    [Fact]
    public async Task Executor_RetriesTransientFailureOnlyBeforeFirstOutput()
    {
        var context = CreateExecutionContext(
            timeoutMilliseconds: 150,
            maximumAttempts: 2);
        context.Adapter.Handler = (_, cancellationToken) =>
            context.Adapter.Calls == 1
                ? GatewayTestResponses.WaitUntilCancelled(cancellationToken)
                : GatewayTestResponses.Successful(
                    context.Invocation,
                    "recovered",
                    cancellationToken: cancellationToken);

        var events = await CollectAsync(context.Service, context.Route, context.Invocation);

        Assert.Equal(2, context.Adapter.Calls);
        Assert.Contains(
            events,
            executionEvent => executionEvent.Type == ProviderExecutionEventType.Completed);
        Assert.Equal(2, events[^1].Attempt);
        Assert.DoesNotContain(
            events,
            executionEvent => executionEvent.Type == ProviderExecutionEventType.Error);
    }

    [Fact]
    public async Task Executor_DoesNotRetryAfterPartialTextWasEmitted()
    {
        var context = CreateExecutionContext(maximumAttempts: 3);
        context.Adapter.Handler = (_, cancellationToken) =>
            FailAfterDeltaAsync(cancellationToken);

        var events = await CollectAsync(context.Service, context.Route, context.Invocation);

        Assert.Equal(1, context.Adapter.Calls);
        Assert.Equal(ProviderExecutionEventType.TextDelta, events[0].Type);
        Assert.Equal(ProviderExecutionEventType.Error, events[^1].Type);
        Assert.Equal("provider_unavailable", events[^1].Error?.Code);
    }

    [Fact]
    public async Task Executor_HonorsCallerCancellation()
    {
        var context = CreateExecutionContext(timeoutMilliseconds: 5000);
        context.Adapter.Handler = (_, cancellationToken) =>
            GatewayTestResponses.WaitUntilCancelled(cancellationToken);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await CollectAsync(
                context.Service,
                context.Route,
                context.Invocation,
                cancellation.Token));
    }

    [Fact]
    public async Task CircuitBreaker_OpensAfterThreshold_AndAllowsOneHalfOpenTrial()
    {
        var routeOptions = GatewayTestOptions.Route();
        var runtime = GatewayTestOptions.Runtime(routeOptions);
        runtime.RequestTimeoutMilliseconds = 500;
        runtime.MaximumAttempts = 1;
        runtime.CircuitFailureThreshold = 2;
        runtime.CircuitOpenSeconds = 10;
        var clock = new FakeGatewayClock(Start);
        var adapter = new FakeModelProviderAdapter(
            routeOptions.AdapterId,
            GatewayTaskKind.Dialogue);
        adapter.Handler = (_, cancellationToken) =>
            ThrowTransientAsync(cancellationToken);
        var service = new ProviderExecutionService(
            new ProviderCircuitBreaker(
                GatewayTestOptions.Options(runtime),
                clock),
            GatewayTestOptions.Options(runtime));
        var route = new ResolvedProviderRoute(routeOptions, adapter);
        var invocation = CreateInvocation();

        await CollectAsync(service, route, invocation);
        await CollectAsync(service, route, invocation);
        var openEvents = await CollectAsync(service, route, invocation);

        Assert.Equal(2, adapter.Calls);
        Assert.Equal("provider_circuit_open", Assert.Single(openEvents).Error?.Code);

        clock.Advance(TimeSpan.FromSeconds(11));
        adapter.Handler = (_, cancellationToken) =>
            GatewayTestResponses.Successful(
                invocation,
                "half-open",
                cancellationToken: cancellationToken);
        var halfOpenEvents = await CollectAsync(service, route, invocation);
        Assert.Contains(
            halfOpenEvents,
            executionEvent => executionEvent.Type == ProviderExecutionEventType.Completed);
        Assert.Equal(3, adapter.Calls);
    }

    [Fact]
    public async Task QuotaFailures_DoNotOpenProviderCircuit()
    {
        var routeOptions = GatewayTestOptions.Route();
        var runtime = GatewayTestOptions.Runtime(routeOptions);
        runtime.MaximumAttempts = 1;
        runtime.CircuitFailureThreshold = 1;
        runtime.CircuitOpenSeconds = 60;
        var clock = new FakeGatewayClock(Start);
        var adapter = new FakeModelProviderAdapter(
            routeOptions.AdapterId,
            GatewayTaskKind.Dialogue);
        adapter.Handler = (_, cancellationToken) =>
            ThrowQuotaAsync(cancellationToken);
        var service = new ProviderExecutionService(
            new ProviderCircuitBreaker(GatewayTestOptions.Options(runtime), clock),
            GatewayTestOptions.Options(runtime));
        var route = new ResolvedProviderRoute(routeOptions, adapter);
        var invocation = CreateInvocation();

        var failed = await CollectAsync(service, route, invocation);
        var recovered = await CollectAsync(service, route, invocation);

        Assert.Equal("provider_quota_reached", Assert.Single(failed).Error?.Code);
        Assert.Equal("provider_quota_reached", Assert.Single(recovered).Error?.Code);
        Assert.Equal(2, adapter.Calls);
    }

    [Fact]
    public async Task Quota_LimitsConcurrencyRequestsAndOutputUnits_ThenReleases()
    {
        var runtime = GatewayTestOptions.Runtime();
        runtime.MaximumConcurrentRequestsPerDevice = 1;
        runtime.MaximumRequestsPerMinutePerDevice = 2;
        runtime.MaximumOutputUnitsPerMinutePerDevice = 4;
        var clock = new FakeGatewayClock(Start);
        var limiter = new GatewayUsageLimiter(
            GatewayTestOptions.Options(runtime),
            clock);

        Assert.True(limiter.TryAcquire("device-1", 3000, out var first));
        Assert.NotNull(first);
        Assert.False(limiter.TryAcquire("device-1", 1000, out _));
        first.Dispose();

        Assert.True(limiter.TryAcquire("device-1", 1000, out var second));
        Assert.NotNull(second);
        second.Dispose();
        Assert.False(limiter.TryAcquire("device-1", 1000, out _));

        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True(limiter.TryAcquire("device-1", 1000, out var afterWindow));
        afterWindow?.Dispose();
    }

    [Fact]
    public async Task ReplayReport_IsBoundToManifestVersion_AndOmitsRawReplies()
    {
        var routeOptions = GatewayTestOptions.Route();
        var runtime = GatewayTestOptions.Runtime(routeOptions);
        var adapter = new FakeModelProviderAdapter(
            routeOptions.AdapterId,
            GatewayTaskKind.Dialogue);
        var clock = new FakeGatewayClock(Start);
        adapter.Handler = (invocation, cancellationToken) =>
        {
            var input = invocation.Input[0].Text;
            clock.Advance(TimeSpan.FromMilliseconds(25));
            return GatewayTestResponses.Successful(
                invocation,
                input == "first" ? "raw-reply-one" : "raw-reply-two",
                cancellationToken: cancellationToken);
        };
        var registry = new ModelRouteRegistry(
            [adapter],
            GatewayTestOptions.Options(runtime));
        var executor = new ProviderExecutionService(
            new ProviderCircuitBreaker(
                GatewayTestOptions.Options(runtime),
                clock),
            GatewayTestOptions.Options(runtime));
        var evaluator = new ReplayEvaluator(executor, registry, clock);
        var cases = new[]
        {
            new GatewayReplayCase(
                "case-1",
                CreateInvocation("first"),
                ExpectedReplyText: "raw-reply-one"),
            new GatewayReplayCase(
                "case-2",
                CreateInvocation("second"),
                ExpectedReplyText: "intentionally-wrong")
        };

        var report = await evaluator.RunAsync(
            routeOptions.Route,
            GatewayTaskKind.Dialogue,
            GatewayProtocol.DialogueOutputContract,
            cases);
        var serialized = JsonSerializer.Serialize(report, GatewayJson.Options);

        Assert.Equal("manifest.test-1", report.ManifestVersion);
        Assert.Equal(2, report.Total);
        Assert.Equal(1, report.Passed);
        Assert.DoesNotContain("raw-reply-one", serialized);
        Assert.DoesNotContain("raw-reply-two", serialized);
        Assert.Equal(25, report.Results[0].LatencyMilliseconds);
    }

    private static ExecutionContext CreateExecutionContext(
        string replyText = "ok",
        int timeoutMilliseconds = 150,
        int maximumAttempts = 2)
    {
        var routeOptions = GatewayTestOptions.Route();
        var runtime = GatewayTestOptions.Runtime(routeOptions);
        runtime.RequestTimeoutMilliseconds = timeoutMilliseconds;
        runtime.MaximumAttempts = maximumAttempts;
        var clock = new FakeGatewayClock(Start);
        var adapter = new FakeModelProviderAdapter(
            routeOptions.AdapterId,
            GatewayTaskKind.Dialogue);
        var invocation = CreateInvocation();
        adapter.Handler = (_, cancellationToken) =>
            GatewayTestResponses.Successful(
                invocation,
                replyText,
                cancellationToken: cancellationToken);
        var service = new ProviderExecutionService(
            new ProviderCircuitBreaker(
                GatewayTestOptions.Options(runtime),
                clock),
            GatewayTestOptions.Options(runtime));
        return new(
            service,
            new ResolvedProviderRoute(routeOptions, adapter),
            invocation,
            adapter);
    }

    private static ProviderInvocation CreateInvocation(string text = "hello") =>
        new(
            Guid.NewGuid(),
            "dialogue.default",
            GatewayTaskKind.Dialogue,
            GatewayProtocol.DialogueOutputContract,
            MaxOutputCharacters: 1000,
            [new GatewayInputPart("text", text, MediaType: null, Base64Data: null)]);

    private static async Task<List<ProviderExecutionEvent>> CollectAsync(
        ProviderExecutionService service,
        ResolvedProviderRoute route,
        ProviderInvocation invocation,
        CancellationToken cancellationToken = default)
    {
        var events = new List<ProviderExecutionEvent>();
        await foreach (var executionEvent in service.ExecuteAsync(
                           route,
                           invocation,
                           cancellationToken))
        {
            events.Add(executionEvent);
        }

        return events;
    }

    private static async IAsyncEnumerable<ProviderStreamChunk> FailAfterDeltaAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new ProviderStreamChunk(
            ProviderChunkKind.TextDelta,
            "partial",
            StructuredJson: null);
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        throw new ProviderTransientException("transient after output");
    }

    private static IAsyncEnumerable<ProviderStreamChunk> ThrowTransientAsync(
        CancellationToken cancellationToken) =>
        new ThrowingProviderStream(
            new ProviderTransientException("transient before output"),
            cancellationToken);

    private static IAsyncEnumerable<ProviderStreamChunk> ThrowQuotaAsync(
        CancellationToken cancellationToken) =>
        new ThrowingProviderStream(
            new ProviderQuotaException("local quota reached"),
            cancellationToken);

    private sealed record ExecutionContext(
        ProviderExecutionService Service,
        ResolvedProviderRoute Route,
        ProviderInvocation Invocation,
        FakeModelProviderAdapter Adapter);

    private sealed class ThrowingProviderStream(
        Exception exception,
        CancellationToken cancellationToken) : IAsyncEnumerable<ProviderStreamChunk>
    {
        public IAsyncEnumerator<ProviderStreamChunk> GetAsyncEnumerator(
            CancellationToken enumeratorCancellationToken = default) =>
            new Enumerator(exception, cancellationToken, enumeratorCancellationToken);

        private sealed class Enumerator(
            Exception exception,
            CancellationToken streamCancellation,
            CancellationToken enumeratorCancellation) : IAsyncEnumerator<ProviderStreamChunk>
        {
            public ProviderStreamChunk Current => default!;

            public ValueTask<bool> MoveNextAsync()
            {
                if (streamCancellation.IsCancellationRequested
                    || enumeratorCancellation.IsCancellationRequested)
                {
                    return ValueTask.FromCanceled<bool>(
                        enumeratorCancellation.IsCancellationRequested
                            ? enumeratorCancellation
                            : streamCancellation);
                }

                return ValueTask.FromException<bool>(exception);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
