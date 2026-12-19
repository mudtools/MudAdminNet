using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Jobs;

/// <summary>
/// 调度日志清理任务（docs/需求说明-01-系统基础设施.md J1）：删除超过保留期的 sys_job_log。
/// 保留期取 <c>Retention:JobLogDays</c>（默认 30 天，≤0 不清理）；
/// 由部署侧按需挂 Cron 触发器（SchedulingSlices 清单中的 jobLogClean 项），不引入常驻轮询。
/// </summary>
[JobExecutor("jobLogClean", Group = "mudadmin", Description = "清理超期调度执行日志", CustomSchedulable = true,
    ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed partial class JobLogCleanJob(
    ILogger<JobLogCleanJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMonitorCleanupStore cleanupStore,
    IOptions<RetentionOptions> retention,
    TimeProvider timeProvider) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var retentionDays = retention.Value.JobLogDays;
        if (retentionDays <= 0)
        {
            return JobExecutionResult.Success("未配置日志保留期，跳过清理");
        }

        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        var deleted = await cleanupStore.PurgeJobLogsAsync(cutoff, ct);
        Log.LogInformation1(Logger, deleted, retentionDays, cutoff);
        return JobExecutionResult.Success($"清理超期调度日志 {deleted} 条（保留 {retentionDays} 天）");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "已清理超期调度日志 {Count} 条（保留 {Days} 天，截止 {Cutoff}）")]
        public static partial void LogInformation1(ILogger logger, int count, int days, DateTime cutoff);

    }
}
