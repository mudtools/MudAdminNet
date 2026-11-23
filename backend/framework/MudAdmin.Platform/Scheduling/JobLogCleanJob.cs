using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Domain.System;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 调度日志清理任务（observability-remediation-plan J1）：删除超过保留期的 sys_job_log。
/// 保留期取 Scheduling:JobLogRetentionDays（默认 30 天，≤0 不清理）；
/// 由部署侧按需挂 Cron 触发器（Scheduling:Jobs 配置 Type=jobLogClean），不引入常驻轮询。
/// </summary>
[JobExecutor("jobLogClean", Group = "mudadmin", Description = "清理超期调度执行日志")]
public sealed partial class JobLogCleanJob(
    ILogger<JobLogCleanJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IFreeSql fsql,
    IOptions<SchedulingOptions> options) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var retentionDays = options.Value.JobLogRetentionDays;
        if (retentionDays <= 0)
        {
            return JobExecutionResult.Success("未配置日志保留期，跳过清理");
        }

        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        var deleted = await fsql.Delete<SysJobLog>().Where(a => a.StartTime < cutoff).ExecuteAffrowsAsync(ct);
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