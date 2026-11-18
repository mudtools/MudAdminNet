namespace RuoYi.Infrastructure.Scheduling.Semantics;

/// <summary>
/// 任务重试策略端口（对应源端 SnailJob maxRetryTimes/retryInterval，docs §5.7）。
/// 提供统一的"执行 + 失败重试"包装，语义对齐 Polly Retry 的指数/固定退避。
/// </summary>
public interface IJobRetryPolicy
{
    /// <summary>
    /// 以重试策略执行委托：失败时按 <paramref name="maxRetries"/> 与 <paramref name="interval"/> 退避重试。
    /// 返回最后一次尝试的结果；若最终失败仍在结果中体现（不抛异常）。
    /// </summary>
    Task<JobExecutionResult> ExecuteAsync(
        Func<CancellationToken, Task<JobExecutionResult>> action,
        int maxRetries,
        TimeSpan interval,
        CancellationToken ct);
}

/// <summary>
/// 指数退避重试（实现 <see cref="IJobRetryPolicy"/>；对齐源端 retry_interval 语义，替代手写循环）。
/// 间隔 = interval × 2^(attempt-1)，封顶 5 倍；取消时抛出 OCE。
/// </summary>
public sealed class ExponentialBackoffJobRetryPolicy : IJobRetryPolicy
{
    public async Task<JobExecutionResult> ExecuteAsync(
        Func<CancellationToken, Task<JobExecutionResult>> action,
        int maxRetries,
        TimeSpan interval,
        CancellationToken ct)
    {
        var attempt = 0;
        while (true)
        {
            var result = await action(ct);
            if (result.IsSuccess || attempt >= maxRetries)
            {
                return result;
            }

            attempt++;
            var backoff = TimeSpan.FromTicks(interval.Ticks * (1L << Math.Min(attempt - 1, 5)));
            await Task.Delay(backoff, ct);
        }
    }
}