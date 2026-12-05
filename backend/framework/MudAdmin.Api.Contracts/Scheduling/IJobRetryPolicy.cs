using MudAdmin.Api.Contracts.Scheduling;
namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 任务重试策略端口（对应源端 SnailJob maxRetryTimes/retryInterval，docs/需求说明-01-系统基础设施.md）。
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