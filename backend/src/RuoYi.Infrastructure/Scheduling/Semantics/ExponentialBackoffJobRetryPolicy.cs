using RuoYi.Api.Contracts.Scheduling;

namespace RuoYi.Infrastructure.Scheduling.Semantics;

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