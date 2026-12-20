namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 技能运行事件写入端口：装载 / 裁剪 / 引导工具归因三类事件，追加写入独立事件表。
/// 尽力而为语义由实现保证——埋点失败不得影响对话与装配主流程。
/// </summary>
public interface IAiSkillEventRecorder
{
    Task RecordAsync(AiSkillEventEntry entry, CancellationToken ct = default);
}

/// <summary>单条技能运行事件：值对象，字段语义见 <c>SysAiSkillEvent</c>。</summary>
public sealed record AiSkillEventEntry(
    long SkillId,
    long SkillVersionId,
    string? SessionId,
    string EventType,
    string? ToolName = null,
    int? Chars = null,
    long UserId = 0);
