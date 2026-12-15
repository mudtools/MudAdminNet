using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Platform.Scheduling.Jobs;

/// <summary>
/// 操作日志清理任务（docs/需求说明-01-系统基础设施.md）：分批删除超过保留期的 sys_oper_log。
/// 保留期取 <c>Retention:OperLogDays</c>（默认 180 天，≤0 不清理）；
/// 由部署侧在 JobWorker 挂 Cron 触发器（SchedulingSlices 清单中的 operLogClean 项）。
/// 分批与方言兼容细节由 <see cref="IMonitorCleanupStore"/> 实现，本类只负责触发与汇报。
/// </summary>
[JobExecutor("operLogClean", Group = "mudadmin", Description = "清理超期操作日志", CustomSchedulable = true,
    ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed partial class OperLogCleanJob(
    ILogger<OperLogCleanJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMonitorCleanupStore cleanupStore,
    IOptions<RetentionOptions> retention,
    TimeProvider timeProvider) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>单批删除条数（控制事务大小与锁持有时间）</summary>
    private const int BatchSize = 5000;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var retentionDays = retention.Value.OperLogDays;
        if (retentionDays <= 0)
        {
            return JobExecutionResult.Success("未配置操作日志保留期，跳过清理");
        }

        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        var total = await cleanupStore.PurgeOperLogsAsync(cutoff, BatchSize, ct);

        OperLogMetrics.OnCleaned(total);
        Log.LogInformation1(Logger, total, retentionDays, cutoff);
        return JobExecutionResult.Success($"清理超期操作日志 {total} 条（保留 {retentionDays} 天）");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "已清理超期操作日志 {Count} 条（保留 {Days} 天，截止 {Cutoff}）")]
        public static partial void LogInformation1(ILogger logger, int count, int days, DateTime cutoff);

    }
}
