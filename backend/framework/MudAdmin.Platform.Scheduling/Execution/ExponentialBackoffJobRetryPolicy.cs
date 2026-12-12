using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Execution;

/// <summary>
/// 指数退避重试（实现 <see cref="IJobRetryPolicy"/>；对齐源端 retry_interval 语义，替代手写循环）。
/// 间隔 = interval × 2^(attempt-1)，指数封顶 2^5=32 倍；action 抛异常（非 OCE）与返回 Failure 同等重试；取消时抛出 OCE。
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
            JobExecutionResult result;
            try
            {
                result = await action(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = JobExecutionResult.FromException(ex);
            }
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