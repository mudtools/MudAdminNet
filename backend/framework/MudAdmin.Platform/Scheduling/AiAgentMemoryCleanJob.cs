using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// AI 长期记忆过期清理任务（docs/PRD/AI能力完善方案.md FR-1.4）：
/// 物理删除 <c>expire_time</c> 已到期的记忆（含逻辑删除行），分批执行，单批中断后重跑幂等；
/// 删除数量写入任务日志，作为"可审计"的清理记录。
/// </summary>
[JobExecutor("aiAgentMemoryClean", Group = "mudadmin", Description = "清理已到期的 AI 长期记忆")]
public sealed partial class AiAgentMemoryCleanJob(
    ILogger<AiAgentMemoryCleanJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMonitorCleanupStore cleanupStore,
    TimeProvider timeProvider) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>单批删除条数（控制事务大小与参数数量）</summary>
    private const int BatchSize = 400;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var purged = await cleanupStore.PurgeExpiredAiMemoriesAsync(now, BatchSize, ct);
        Log.LogPurged(Logger, purged, now);
        return JobExecutionResult.Success($"清理到期 AI 记忆 {purged} 条");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "已清理到期 AI 记忆 {Count} 条（截止 {Cutoff}）")]
        public static partial void LogPurged(ILogger logger, int count, DateTime cutoff);
    }
}
