using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 瞬态错误重试装饰器（模型链最内层，紧贴裸客户端）：
/// 非流式整次重试；流式仅在预取首个增量前重试，一旦向下游交付任何增量后异常绝不重试。
/// </summary>
internal sealed partial class AiRetryingChatClient(
    IChatClient innerClient,
    IOptionsMonitor<AiOptions> retryOptions,
    TimeProvider timeProvider,
    string? modelKey,
    ILogger<AiRetryingChatClient>? logger = null) : DelegatingChatClient(innerClient)
{
    private const double JitterRatio = 0.2;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var retry = retryOptions.CurrentValue.Model.Retry;
        if (!retry.Enabled || retry.MaxAttempts <= 0)
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        var retried = false;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
                if (retried)
                {
                    AiChatMetrics.OnLlmRetry(modelKey, "success");
                }

                return response;
            }
            catch (Exception ex) when (CanRetry(ex, cancellationToken))
            {
                if (attempt >= retry.MaxAttempts)
                {
                    AiChatMetrics.OnLlmRetry(modelKey, "exhausted");
                    throw;
                }

                retried = true;
                await DelayBeforeNextAttemptAsync(retry, attempt, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AiChatMetrics.OnLlmRetry(modelKey, "non_retryable");
                throw;
            }
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var retry = retryOptions.CurrentValue.Model.Retry;
        if (!retry.Enabled || retry.MaxAttempts <= 0)
        {
            await foreach (var item in base.GetStreamingResponseAsync(messages, options, cancellationToken)
                               .WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }

            yield break;
        }

        IAsyncEnumerator<ChatResponseUpdate>? enumerator = null;
        ChatResponseUpdate? first = null;
        var hasFirst = false;
        var retried = false;
        for (var attempt = 0; ; attempt++)
        {
            if (enumerator is not null)
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
                enumerator = null;
            }

            try
            {
                enumerator = base.GetStreamingResponseAsync(messages, options, cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);
                hasFirst = await enumerator.MoveNextAsync().ConfigureAwait(false);
                if (hasFirst)
                {
                    first = enumerator.Current;
                }

                if (retried)
                {
                    AiChatMetrics.OnLlmRetry(modelKey, "success");
                }

                break;
            }
            catch (Exception ex) when (CanRetry(ex, cancellationToken))
            {
                if (attempt >= retry.MaxAttempts)
                {
                    AiChatMetrics.OnLlmRetry(modelKey, "exhausted");
                    throw;
                }

                retried = true;
                await DelayBeforeNextAttemptAsync(retry, attempt, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AiChatMetrics.OnLlmRetry(modelKey, "non_retryable");
                throw;
            }
        }

        // 首帧预取成功后才进入交付阶段：此后的任何异常直接向上传播，不再重试也不重发首帧
        if (!hasFirst || enumerator is null)
        {
            if (enumerator is not null)
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }

            yield break;
        }

        await using (enumerator.ConfigureAwait(false))
        {
            yield return first!;
            while (await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                yield return enumerator.Current;
            }
        }
    }

    private static bool CanRetry(Exception exception, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return false;
        }

        return IsTransient(exception);
    }

    internal static bool IsTransient(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException http)
            {
                if (http.StatusCode is { } status)
                {
                    return status == HttpStatusCode.RequestTimeout
                        || status == (HttpStatusCode)429
                        || (int)status >= 500;
                }

                return true;
            }

            if (current is SocketException)
            {
                return true;
            }

            if (current is OperationCanceledException && !ReferenceEquals(current, exception))
            {
                return true;
            }
        }

        return exception is OperationCanceledException;
    }

    private async Task DelayBeforeNextAttemptAsync(AiModelRetryOptions retry, int retryIndex, CancellationToken ct)
    {
        var delay = ComputeDelay(retry, retryIndex);
        if (delay <= TimeSpan.Zero)
        {
            return;
        }

        if (logger is not null && logger.IsEnabled(LogLevel.Debug))
        {
            Log.LogRetryDelay(logger, modelKey, delay.TotalMilliseconds, retryIndex + 1);
        }

        await Task.Delay(delay, timeProvider, ct).ConfigureAwait(false);
    }

    internal static TimeSpan ComputeDelay(AiModelRetryOptions retry, int retryIndex)
    {
        var baseDelay = Math.Max(0, retry.BaseDelayMs);
        if (baseDelay == 0)
        {
            return TimeSpan.Zero;
        }

        var maxDelay = Math.Max(baseDelay, retry.MaxDelayMs);
        var scaled = Math.Min(maxDelay, baseDelay * Math.Pow(2, Math.Clamp(retryIndex, 0, 10)));
        var jitter = 1 + ((Random.Shared.NextDouble() * 2 - 1) * JitterRatio);
        var milliseconds = Math.Min(maxDelay, Math.Max(1, scaled * jitter));
        return TimeSpan.FromMilliseconds(milliseconds);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "模型 {ModelKey} 瞬态失败，等待 {DelayMs:F0}ms 后执行第 {RetryIndex} 次重试")]
        public static partial void LogRetryDelay(ILogger logger, string? modelKey, double delayMs, int retryIndex);
    }
}
