using Microsoft.Extensions.Logging;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 技能运行事件存储（sys_ai_skill_event）：追加写，埋点失败只告警，绝不影响装配与对话主流程。
/// </summary>
public sealed partial class AiSkillEventStore(
    IFreeSql fsql,
    ILogger<AiSkillEventStore> logger) : IAiSkillEventRecorder
{
    public async Task RecordAsync(AiSkillEventEntry entry, CancellationToken ct = default)
    {
        try
        {
            // 走 Insert 实体路径：雪花主键与 create_time/create_by 由审计 AOP 回填
            await fsql.Insert(new SysAiSkillEvent
            {
                SkillId = entry.SkillId,
                SkillVersionId = entry.SkillVersionId,
                SessionId = entry.SessionId,
                EventType = entry.EventType,
                ToolName = entry.ToolName,
                Chars = entry.Chars
            }).ExecuteAffrowsAsync(ct);
        }
        catch (Exception ex)
        {
            Log.LogRecordFailed(logger, ex, entry.SkillVersionId, entry.EventType);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能运行事件写入失败（版本 {SkillVersionId}，事件 {EventType}），不影响主流程")]
        public static partial void LogRecordFailed(ILogger logger, Exception exception,
            long skillVersionId, string? eventType);
    }
}
