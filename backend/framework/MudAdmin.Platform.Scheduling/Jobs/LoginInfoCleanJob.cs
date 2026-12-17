using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Platform.Scheduling.Jobs;

/// <summary>
/// 登录日志清理任务：分批删除超过保留期的 sys_login_info（登录成功/失败审计记录）。
/// 保留期取 <c>Retention:LoginLogDays</c>（默认 90 天，≤0 不清理）；
/// 由部署侧在 JobWorker 挂 Cron 触发器（SchedulingSlices 清单中的 loginInfoClean 项）。
/// <para>
/// 登录日志只增不减，长期不清理会持续膨胀；与操作日志分开设置保留期，便于按审计要求独立调整。
/// </para>
/// </summary>
[JobExecutor("loginInfoClean", Group = SchedulingConstants.DefaultGroup, Description = "清理超期登录日志", CustomSchedulable = true,
    ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed partial class LoginInfoCleanJob(
    ILogger<LoginInfoCleanJob> logger,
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
        var retentionDays = retention.Value.LoginLogDays;
        if (retentionDays <= 0)
        {
            return JobExecutionResult.Success("未配置登录日志保留期，跳过清理");
        }

        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        var deleted = await cleanupStore.PurgeLoginInfosAsync(cutoff, BatchSize, ct);
        Log.LogInformation1(Logger, deleted, retentionDays, cutoff);
        return JobExecutionResult.Success($"清理超期登录日志 {deleted} 条（保留 {retentionDays} 天）");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "已清理超期登录日志 {Count} 条（保留 {Days} 天，截止 {Cutoff}）")]
        public static partial void LogInformation1(ILogger logger, int count, int days, DateTime cutoff);
    }
}
