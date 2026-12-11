using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// 智能体版本与技能包版本行的归一关系（复合主键承担唯一性约束）。
/// <para>
/// 引用关系表是技能包引用的<b>唯一真相</b>；发布快照 JSON 不保存技能包 ID
/// （与知识库/MCP/子智能体引用同口径），运行期由关系表按发布版本回填。
/// </para>
/// <para>
/// <see cref="SkillPackageId"/> 指向 <see cref="SysAiSkillPackage"/> 的<b>具体版本行</b>：
/// 引用即冻结，技能包后续升版、停用不影响已发布快照（不静默换新版）。
/// </para>
/// </summary>
public sealed class AgentSkillRef : EntityBase
{
    public long AgentVersionId { get; set; }

    /// <summary>被冻结的技能包版本行 ID</summary>
    public long SkillPackageId { get; set; }

    public static AgentSkillRef Create(long agentVersionId, long skillPackageId)
        => new() { AgentVersionId = agentVersionId, SkillPackageId = skillPackageId };
}
