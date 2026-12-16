using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Platform.Scheduling.Jobs;

/// <summary>
/// AI 自动运行记录清理任务（docs/PRD/AI智能体自动任务运行时方案.md P3）：
/// 按结束时刻分批物理删除超期的<b>已终态</b>运行行；保留期取 <c>Retention:AiAgentRunDays</c>（默认 90 天，≤0 不清理）。
/// <para>
/// 运行中记录永不进入清理范围；会话轮次与操作日志不受本任务影响（归档口径为「运行行到期删除」）。
/// </para>
/// </summary>
[JobExecutor("aiAgentRunClean", Group = "mudadmin", Description = "清理超期 AI 自动运行记录",
    CustomSchedulable = true, ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed partial class AiAgentRunCleanJob(
    ILogger<AiAgentRunCleanJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IAiAgentRunStore runStore,
    IOptions<RetentionOptions> retention,
    TimeProvider timeProvider) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>单批删除条数（控制事务规模与 SQLite 参数上限）</summary>
    private const int BatchSize = 400;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        var retentionDays = retention.Value.AiAgentRunDays;
        if (retentionDays <= 0)
        {
            return JobExecutionResult.Success("未配置自动运行保留期，跳过清理");
        }

        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        var total = 0;
        int deleted;
        do
        {
            deleted = await runStore.PurgeExpiredTerminalAsync(cutoff, BatchSize, ct);
            total += deleted;
        }
        while (deleted == BatchSize);

        Log.LogCleaned(Logger, total, retentionDays, cutoff);
        return JobExecutionResult.Success(
            $"清理超期自动运行记录 {total} 条（保留 {retentionDays} 天）");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "已清理超期自动运行记录 {Count} 条（保留 {Days} 天，截止 {Cutoff}）")]
        public static partial void LogCleaned(ILogger logger, int count, int days, DateTime cutoff);
    }
}
