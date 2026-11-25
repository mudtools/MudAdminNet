using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Log;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// AI 会话清理任务（docs/ai-assistant-remediation-plan.md ADR-15）：按最后消息时间分批删除超期会话与轮次。
/// 保留期取 <c>Scheduling:AiChatSessionRetentionDays</c>（默认 90 天，≤0 不清理）。
/// <para>
/// 清理必须<b>连逻辑删除的会话一起物理清除</b>（<c>DisableGlobalFilter</c>），否则删除过的会话行永久残留；
/// 轮次按会话主键 IN 删除（批大小 400，兼容 SQLite 999 变量上限），避免区间删除误伤未超期会话。
/// 单批中断后重跑幂等。
/// </para>
/// </summary>
[JobExecutor("aiChatSessionClean", Group = "mudadmin", Description = "清理超期 AI 会话")]
public sealed partial class AiChatSessionCleanJob(
    ILogger<AiChatSessionCleanJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IFreeSql fsql,
    IOptions<SchedulingOptions> options,
    TimeProvider timeProvider) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>单批会话数（控制 IN 参数数量与事务大小）</summary>
    private const int BatchSize = 400;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var retentionDays = options.Value.AiChatSessionRetentionDays;
        if (retentionDays <= 0)
        {
            return JobExecutionResult.Success("未配置 AI 会话保留期，跳过清理");
        }

        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-retentionDays);
        var sessions = 0;
        var turns = 0;

        while (true)
        {
            // 含逻辑删除的会话：否则 del_flag=1 的行永远留在表里
            var ids = await fsql.Select<SysAiChatSession>()
                .DisableGlobalFilter()
                .Where(a => a.LastMessageAt < cutoff)
                .OrderBy(a => a.Id)
                .Limit(BatchSize)
                .ToListAsync(a => a.Id, ct);
            if (ids.Count == 0)
            {
                break;
            }

            var deletedTurns = await fsql.Delete<SysAiChatTurn>()
                .Where(a => ids.Contains(a.SessionPk))
                .ExecuteAffrowsAsync(ct);
            var deletedSessions = await fsql.Delete<SysAiChatSession>()
                .DisableGlobalFilter()
                .Where(a => ids.Contains(a.Id))
                .ExecuteAffrowsAsync(ct);
            turns += deletedTurns;
            sessions += deletedSessions;

            // 并发删除等导致本批为 0 时退出，避免同一批 ID 反复查询
            if (ids.Count < BatchSize || deletedSessions == 0)
            {
                break;
            }
        }

        Log.LogInformation1(Logger, sessions, turns, retentionDays, cutoff);
        return JobExecutionResult.Success(
            $"清理超期 AI 会话 {sessions} 个、轮次 {turns} 条（保留 {retentionDays} 天）");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "已清理超期 AI 会话 {Sessions} 个、轮次 {Turns} 条（保留 {Days} 天，截止 {Cutoff}）")]
        public static partial void LogInformation1(ILogger logger, int sessions, int turns, int days, DateTime cutoff);
    }
}
