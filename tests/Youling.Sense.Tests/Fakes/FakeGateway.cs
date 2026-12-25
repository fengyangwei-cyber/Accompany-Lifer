using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using Youling.Gateway.Protocol;
using Youling.Gateway.Providers;
using Youling.Gateway.Routing;
using Youling.Gateway.Security;

namespace Youling.Sense.Tests.Fakes;

internal sealed class FakeGatewayClock(DateTimeOffset utcNow) : IGatewayClock
{
    public DateTimeOffset UtcNow { get; private set; } = utcNow;

    public void Advance(TimeSpan duration)
    {
        UtcNow += duration;
    }
}

internal sealed class FakeModelProviderAdapter : IModelProviderAdapter
{
    public FakeModelProviderAdapter(
        string adapterId = "fake-adapter",
        params GatewayTaskKind[] supportedTasks)
    {
        Descriptor = new ProviderAdapterDescriptor(
            adapterId,
            supportedTasks.ToHashSet());
    }

    public ProviderAdapterDescriptor Descriptor { get; }
    public int Calls { get; private set; }
    public Func<ProviderInvocation, CancellationToken, IAsyncEnumerable<ProviderStreamChunk>>
        Handler { get; set; } = (_, _) => throw new InvalidOperationException("No handler was configured.");

    public async IAsyncEnumerable<ProviderStreamChunk> ExecuteAsync(
        ProviderInvocation invocation,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Calls++;
        await foreach (var chunk in Handler(invocation, cancellationToken)
                           .WithCancellation(cancellationToken)
                           .ConfigureAwait(false))
        {
            yield return chunk;
        }
    }
}

internal static class GatewayTestResponses
{
    public static async IAsyncEnumerable<ProviderStreamChunk> Successful(
        ProviderInvocation invocation,
        string replyText,
        bool includeDelta = true,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        _ = invocation;
        cancellationToken.ThrowIfCancellationRequested();
        if (includeDelta)
        {
            yield return new ProviderStreamChunk(
                ProviderChunkKind.TextDelta,
                replyText,
                StructuredJson: null);
        }

        yield return new ProviderStreamChunk(
            ProviderChunkKind.FinalStructuredOutput,
            TextDelta: null,
            StructuredJson:
                $$"""{"replyText":"{{replyText.Replace("\\", "\\\\").Replace("\"", "\\\"")}}"}""");
        await Task.CompletedTask;
    }

    public static async IAsyncEnumerable<ProviderStreamChunk> FinalOnly(
        string structuredJson,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ProviderStreamChunk(
            ProviderChunkKind.FinalStructuredOutput,
            TextDelta: null,
            structuredJson);
        await Task.CompletedTask;
    }

    public static async IAsyncEnumerable<ProviderStreamChunk> WaitUntilCancelled(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        yield break;
    }
}

internal static class GatewayTestOptions
{
    public static GatewayRouteOptions Route(
        string route = "dialogue.default",
        string adapter = "fake-adapter") =>
        new()
        {
            Route = route,
            AdapterId = adapter,
            ModelId = "neutral-model",
            ModelVersion = "v1",
            PromptId = "youling-dialogue",
            PromptVersion = "p1",
            OutputContract = GatewayProtocol.DialogueOutputContract,
            Tasks = [GatewayTaskKind.Dialogue],
            Enabled = true
        };

    public static GatewayRuntimeOptions Runtime(
        GatewayRouteOptions? route = null) =>
        new()
        {
            ManifestVersion = "manifest.test-1",
            RequestTimeoutMilliseconds = 150,
            MaximumAttempts = 2,
            CircuitFailureThreshold = 2,
            CircuitOpenSeconds = 10,
            MaximumConcurrentRequestsPerDevice = 1,
            MaximumRequestsPerMinutePerDevice = 2,
            MaximumOutputUnitsPerMinutePerDevice = 4,
            Routes = route is null ? [] : [route]
        };

    public static GatewaySecurityOptions Security() =>
        new()
        {
            TokenSigningKey = new string('s', 64),
            TokenLifetimeSeconds = 600,
            RequestClockSkewSeconds = 30,
            Devices =
            {
                ["device-1"] = new GatewayDeviceOptions
                {
                    Secret = new string('d', 64),
                    Scopes = [GatewayScopes.TaskExecute, GatewayScopes.ManifestRead]
                }
            }
        };

    public static IOptions<T> Options<T>(T value) where T : class =>
        Microsoft.Extensions.Options.Options.Create(value);
}
