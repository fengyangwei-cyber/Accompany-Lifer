using Youling.Gateway.Protocol;

namespace Youling.Gateway.Providers;

public sealed record ProviderAdapterDescriptor(
    string AdapterId,
    IReadOnlySet<GatewayTaskKind> SupportedTasks);

public sealed record ProviderInvocation(
    Guid RequestId,
    string Route,
    GatewayTaskKind Task,
    string OutputContract,
    int MaxOutputCharacters,
    IReadOnlyList<GatewayInputPart> Input,
    string? CompanionName = null);

public enum ProviderChunkKind
{
    TextDelta,
    FinalStructuredOutput
}

public sealed record ProviderStreamChunk(
    ProviderChunkKind Kind,
    string? TextDelta,
    string? StructuredJson);

public interface IModelProviderAdapter
{
    ProviderAdapterDescriptor Descriptor { get; }

    IAsyncEnumerable<ProviderStreamChunk> ExecuteAsync(
        ProviderInvocation invocation,
        CancellationToken cancellationToken);
}

/// <summary>供应商明确标记为可在产生任何输出前安全重试的临时错误。</summary>
public sealed class ProviderTransientException(string message) : Exception(message);

/// <summary>供应商永久错误。异常文本不会直接返回给客户端或写入日志。</summary>
public sealed class ProviderPermanentException(string message) : Exception(message);

/// <summary>本机用量额度阻止了调用；额度调整后应能立即恢复，不应触发供应商熔断。</summary>
public sealed class ProviderQuotaException(string message) : Exception(message);

public enum ProviderExecutionStatus
{
    Succeeded,
    InvalidOutput,
    OutputTooLarge,
    Unavailable,
    TimedOut,
    Cancelled,
    Failed
}

public sealed record ProviderExecutionEvent(
    long Sequence,
    int Attempt,
    ProviderExecutionEventType Type,
    string? TextDelta,
    string? ValidatedStructuredJson,
    GatewayStreamError? Error);

public enum ProviderExecutionEventType
{
    TextDelta,
    Completed,
    Error
}

public sealed record ProviderExecutionResult(
    ProviderExecutionStatus Status,
    int Attempts,
    long EmittedTextCharacters,
    GatewayStreamError? Error);
