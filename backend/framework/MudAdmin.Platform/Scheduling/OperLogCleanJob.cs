using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Log;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 操作日志清理任务（operlog-remediation-plan A9）：分批删除超过保留期的 sys_oper_log。
/// 保留期取 Scheduling:OperLogRetentionDays（默认 180 天，≤0 不清理）；
/// 由部署侧在 JobWorker 挂 Cron 触发器（Scheduling:Jobs 配置 Type=operLogClean）。
/// 按 oper_id 升序分批删除，避免大事务长时间锁表；单批中断后重跑幂等。
/// </summary>
[JobExecutor("operLogClean", Group = "mudadmin", Description = "清理超期操作日志")]
public sealed partial class OperLogCleanJob(
    ILogger<OperLogCleanJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IFreeSql fsql,
    IOptions<SchedulingOptions> options,
    TimeProvider timeProvider) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>单批删除条数（控制事务大小与锁持有时间）</summary>
    private const int BatchSize = 5000;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var retentionDays = options.Value.OperLogRetentionDays;
        if (retentionDays <= 0)
        {
            return JobExecutionResult.Success("未配置操作日志保留期，跳过清理");
        }

        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        var total = 0;

        while (true)
        {
            var ids = await fsql.Select<SysOperLog>()
                .Where(a => a.OperTime < cutoff)
                .OrderBy(a => a.OperId)
                .Take(BatchSize)
                .ToListAsync(a => a.OperId, ct);
            if (ids.Count == 0)
            {
                break;
            }

            // 按主键区间删除而不是 ids.Contains(...)：5000 个 IN 参数在部分方言（如 SQLite
            // 默认 999 个变量上限）会直接报错；区间 + 原始时间条件等价且不会多删未超期记录。
            var minId = ids[0];
            var maxId = ids[ids.Count - 1];
            var deleted = await fsql.Delete<SysOperLog>()
                .Where(a => a.OperId >= minId && a.OperId <= maxId && a.OperTime < cutoff)
                .ExecuteAffrowsAsync(ct);
            total += deleted;

            // 并发删除等导致本批实际删除 0 行时退出，避免同一批 ID 反复查询形成死循环
            if (ids.Count < BatchSize || deleted == 0)
            {
                break;
            }
        }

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
