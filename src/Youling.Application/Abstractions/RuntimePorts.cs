using Youling.Application.Policy;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;

namespace Youling.Application.Abstractions;

/// <summary>
/// 由基础设施实现的可注入时钟，用于确定性模拟与加速测试。
/// </summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface ISenseEventSource
{
    IAsyncEnumerable<SenseEnvelope> ReadAllAsync(CancellationToken cancellationToken);
}

public interface IPolicyEngine
{
    ValueTask<PolicyDecision> DecideAsync(
        IntentCandidate candidate,
        PolicyContext context,
        CancellationToken cancellationToken);
}

public interface IActionSink
{
    ValueTask DispatchAsync(ActionPlan plan, CancellationToken cancellationToken);
}

