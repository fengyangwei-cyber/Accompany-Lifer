using System.Text.Json;
using Youling.Gateway.Protocol;
using Youling.Gateway.Providers;
using Youling.Gateway.Routing;
using Youling.Gateway.Security;

namespace Youling.Gateway.Replay;

public sealed record GatewayReplayCase(
    string CaseId,
    ProviderInvocation Invocation,
    string ExpectedReplyText);

public sealed record GatewayReplayCaseResult(
    string CaseId,
    bool Passed,
    int Attempts,
    long LatencyMilliseconds,
    string? ErrorCode);

public sealed record GatewayReplayReport(
    string ManifestVersion,
    string Route,
    int Total,
    int Passed,
    IReadOnlyList<GatewayReplayCaseResult> Results);

/// <summary>
/// 按模型/提示词/模板版本回放固定样例，只报告通过状态、尝试次数、延迟和错误码，
/// 不把模型原始回复写入报告。
/// </summary>
public sealed class ReplayEvaluator(
    ProviderExecutionService executionService,
    ModelRouteRegistry routes,
    IGatewayClock clock)
{
    public async ValueTask<GatewayReplayReport> RunAsync(
        string routeName,
        GatewayTaskKind task,
        string outputContract,
        IReadOnlyList<GatewayReplayCase> cases,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cases);
        var route = routes.Resolve(routeName, task, outputContract)
            ?? throw new InvalidOperationException("Replay route is unavailable.");
        var results = new List<GatewayReplayCaseResult>(cases.Count);
        foreach (var replayCase in cases)
        {
            var started = clock.UtcNow;
            var attempts = 0;
            string? replyText = null;
            string? errorCode = null;
            await foreach (var executionEvent in executionService.ExecuteAsync(
                               route,
                               replayCase.Invocation,
                               cancellationToken)
                               .ConfigureAwait(false))
            {
                attempts = Math.Max(attempts, executionEvent.Attempt);
                if (executionEvent.Type == ProviderExecutionEventType.Completed
                    && executionEvent.ValidatedStructuredJson is not null)
                {
                    replyText = JsonSerializer.Deserialize<GatewayStructuredOutput>(
                            executionEvent.ValidatedStructuredJson,
                            GatewayJson.Options)?
                        .ReplyText;
                }
                else if (executionEvent.Type == ProviderExecutionEventType.Error)
                {
                    errorCode = executionEvent.Error?.Code ?? "provider_failed";
                }
            }

            var passed = errorCode is null
                && string.Equals(
                    replyText,
                    replayCase.ExpectedReplyText,
                    StringComparison.Ordinal);
            results.Add(
                new GatewayReplayCaseResult(
                    replayCase.CaseId,
                    passed,
                    attempts,
                    Math.Max(0, (long)(clock.UtcNow - started).TotalMilliseconds),
                    errorCode));
        }

        return new GatewayReplayReport(
            routes.GetManifest().ManifestVersion,
            routeName,
            cases.Count,
            results.Count(result => result.Passed),
            results);
    }
}
