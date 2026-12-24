using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Domain;

/// <summary>
/// 评测集（sys_ai_eval_set）：由生产轨迹转换而来的回归用例集合，支持多模型/多策略横向对比（FR-F.4）。
/// <para>评测集绑定智能体发布版本（<see cref="AgentId"/>/<see cref="AgentVersionId"/>），
/// 批跑按该快照编译执行；<see cref="CasesCount"/> 由用例维护，避免列表页逐次 count。</para>
/// </summary>
public class SysAiEvalSet : AuditableEntity, IAggregateRoot
{
    /// <summary>名称列最大长度</summary>
    public const int NameMaxLength = 128;

    /// <summary>描述列最大长度</summary>
    public const int DescriptionMaxLength = 500;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>评测集名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>描述（用途、来源场景等）</summary>
    public string? Description { get; set; }

    /// <summary>归属用户（仅归属人与超管可见，FR-F.5）</summary>
    public long? OwnerUserId { get; set; }

    /// <summary>关联智能体（评测按其发布版本快照执行）</summary>
    public long AgentId { get; set; }

    /// <summary>关联智能体发布版本</summary>
    public long AgentVersionId { get; set; }

    /// <summary>用例数（由用例写入时同步，列表页直接展示）</summary>
    public int CasesCount { get; set; }
}
