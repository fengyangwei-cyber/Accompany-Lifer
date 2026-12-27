using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using Youling.Gateway.Limits;
using Youling.Gateway.Protocol;
using Youling.Gateway.Routing;
using Youling.Gateway.Validation;

namespace Youling.Gateway.Providers;

/// <summary>
/// 统一执行供应商请求：硬性超时、有上限重试、熔断、输出长度和结构校验。
/// 供应商原始错误文本、模型 ID 配置和内部 SDK 异常不会返回给客户端。
/// </summary>
public sealed class ProviderExecutionService(
    ProviderCircuitBreaker circuitBreaker,
    IOptions<GatewayRuntimeOptions> options)
{
    private const int MaximumChunks = 4096;
    private readonly GatewayRuntimeOptions _options = options.Value;

    public async IAsyncEnumerable<ProviderExecutionEvent> ExecuteAsync(
        ResolvedProviderRoute route,
        ProviderInvocation invocation,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(invocation);
        var channel = Channel.CreateUnbounded<ProviderExecutionEvent>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var producer = ProduceAsync(
            route,
            invocation,
            channel.Writer,
            cancellationToken);

        await foreach (var executionEvent in channel.Reader
                           .ReadAllAsync(cancellationToken)
                           .ConfigureAwait(false))
        {
            yield return executionEvent;
        }

        await producer.ConfigureAwait(false);
    }

    private async Task ProduceAsync(
        ResolvedProviderRoute route,
        ProviderInvocation invocation,
        ChannelWriter<ProviderExecutionEvent> writer,
        CancellationToken callerCancellation)
    {
        long sequence = 0;
        if (!_options.IsValid)
        {
            sequence = await WriteErrorAsync(
                writer,
                sequence,
                attempt: 0,
                "gateway_not_configured",
                retryable: false,
                callerCancellation).ConfigureAwait(false);
            return;
        }

        var ticket = circuitBreaker.TryAcquire(route.Configuration.Route);
        if (ticket is null)
        {
            sequence = await WriteErrorAsync(
                writer,
                sequence,
                attempt: 0,
                "provider_circuit_open",
                retryable: true,
                callerCancellation).ConfigureAwait(false);
            return;
        }

        var attempt = 0;
        while (attempt < _options.MaximumAttempts)
        {
            attempt++;
            using var timeout =
                CancellationTokenSource.CreateLinkedTokenSource(callerCancellation);
            timeout.CancelAfter(_options.RequestTimeoutMilliseconds);
            var streamed = new StringBuilder();
            string? finalJson = null;
            var chunkCount = 0;
            var emittedCharacters = 0;
            var emittedAny = false;

            try
            {
                await using var enumerator = route.Adapter
                    .ExecuteAsync(invocation, timeout.Token)
                    .GetAsyncEnumerator(timeout.Token);
                while (await enumerator.MoveNextAsync().ConfigureAwait(false))
                {
                    var chunk = enumerator.Current
                        ?? throw new ProviderContractViolationException();
                    chunkCount++;
                    if (chunkCount > MaximumChunks || finalJson is not null)
                    {
                        throw new ProviderContractViolationException();
                    }

                    if (chunk.Kind == ProviderChunkKind.TextDelta)
                    {
                        if (string.IsNullOrEmpty(chunk.TextDelta)
                            || chunk.StructuredJson is not null
                            || emittedCharacters + chunk.TextDelta.Length
                            > invocation.MaxOutputCharacters)
                        {
                            throw new ProviderContractViolationException();
                        }

                        emittedCharacters += chunk.TextDelta.Length;
                        streamed.Append(chunk.TextDelta);
                        emittedAny = true;
                        await writer.WriteAsync(
                            new ProviderExecutionEvent(
                                ++sequence,
                                attempt,
                                ProviderExecutionEventType.TextDelta,
                                chunk.TextDelta,
                                ValidatedStructuredJson: null,
                                Error: null),
                            callerCancellation).ConfigureAwait(false);
                    }
                    else if (chunk.Kind == ProviderChunkKind.FinalStructuredOutput)
                    {
                        if (chunk.TextDelta is not null
                            || string.IsNullOrWhiteSpace(chunk.StructuredJson))
                        {
                            throw new ProviderContractViolationException();
                        }

                        finalJson = chunk.StructuredJson;
                    }
                    else
                    {
                        throw new ProviderContractViolationException();
                    }
                }

                if (finalJson is null
                    || !StructuredOutputValidator.TryValidateDialogue(
                        finalJson,
                        invocation.MaxOutputCharacters,
                        emittedAny ? streamed.ToString() : null,
                        out var validated,
                        out _)
                    || validated is null)
                {
                    ticket.Fail();
                    sequence = await WriteErrorAsync(
                        writer,
                        sequence,
                        attempt,
                        "provider_output_invalid",
                        retryable: false,
                        callerCancellation).ConfigureAwait(false);
                    return;
                }

                ticket.Succeed();
                await writer.WriteAsync(
                    new ProviderExecutionEvent(
                        ++sequence,
                        attempt,
                        ProviderExecutionEventType.Completed,
                        TextDelta: null,
                        ValidatedStructuredJson:
                            JsonSerializer.Serialize(validated, GatewayJson.Options),
                        Error: null),
                    callerCancellation).ConfigureAwait(false);
                writer.TryComplete();
                return;
            }
            catch (OperationCanceledException) when (callerCancellation.IsCancellationRequested)
            {
                ticket.Abandon();
                writer.TryComplete(new OperationCanceledException(callerCancellation));
                return;
            }
            catch (OperationCanceledException)
            {
                if (!emittedAny && attempt < _options.MaximumAttempts)
                {
                    continue;
                }

                ticket.Fail();
                sequence = await WriteErrorAsync(
                    writer,
                    sequence,
                    attempt,
                    "provider_timeout",
                    retryable: false,
                    callerCancellation).ConfigureAwait(false);
                return;
            }
            catch (ProviderTransientException)
            {
                if (!emittedAny && attempt < _options.MaximumAttempts)
                {
                    continue;
                }

                ticket.Fail();
                sequence = await WriteErrorAsync(
                    writer,
                    sequence,
                    attempt,
                    "provider_unavailable",
                    retryable: !emittedAny,
                    callerCancellation).ConfigureAwait(false);
                return;
            }
            catch (ProviderContractViolationException)
            {
                ticket.Fail();
                sequence = await WriteErrorAsync(
                    writer,
                    sequence,
                    attempt,
                    "provider_output_invalid",
                    retryable: false,
                    callerCancellation).ConfigureAwait(false);
                return;
            }
            catch (ProviderQuotaException)
            {
                ticket.Abandon();
                sequence = await WriteErrorAsync(
                    writer,
                    sequence,
                    attempt,
                    "provider_quota_reached",
                    retryable: false,
                    callerCancellation).ConfigureAwait(false);
                return;
            }
            catch (ProviderPermanentException)
            {
                ticket.Abandon();
                sequence = await WriteErrorAsync(
                    writer,
                    sequence,
                    attempt,
                    "provider_failed",
                    retryable: false,
                    callerCancellation).ConfigureAwait(false);
                return;
            }
            catch (Exception)
            {
                ticket.Fail();
                sequence = await WriteErrorAsync(
                    writer,
                    sequence,
                    attempt,
                    "provider_failed",
                    retryable: false,
                    callerCancellation).ConfigureAwait(false);
                return;
            }
        }
    }

    private static async Task<long> WriteErrorAsync(
        ChannelWriter<ProviderExecutionEvent> writer,
        long sequence,
        int attempt,
        string code,
        bool retryable,
        CancellationToken cancellationToken)
    {
        var nextSequence = sequence + 1;
        await writer.WriteAsync(
            new ProviderExecutionEvent(
                nextSequence,
                attempt,
                ProviderExecutionEventType.Error,
                TextDelta: null,
                ValidatedStructuredJson: null,
                new GatewayStreamError(code, retryable)),
            cancellationToken).ConfigureAwait(false);
        writer.TryComplete();
        return nextSequence;
    }

    private sealed class ProviderContractViolationException : Exception;
}
