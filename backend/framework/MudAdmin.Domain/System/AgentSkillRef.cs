using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// 智能体版本与技能包的归一关系（复合主键承担唯一性约束）。
/// <para>
/// 引用关系表是技能包引用的<b>唯一真相</b>；发布快照 JSON 不保存技能包 ID
/// （与知识库/MCP/子智能体引用同口径），运行期由关系表按发布版本回填。
/// </para>
/// <para>
/// <see cref="SkillVersion"/> 是发布绑定时冻结的技能业务版本：运行期按该版本读取正文，
/// 版本不一致说明技能内容已被替换，工具直接缺席而不是静默用新正文冒充旧快照。
/// </para>
/// </summary>
public sealed class AgentSkillRef : EntityBase
{
    public long AgentVersionId { get; set; }

    public long SkillPackageId { get; set; }

    /// <summary>绑定时的技能版本（发布冻结）</summary>
    public int SkillVersion { get; set; }

    public static AgentSkillRef Create(long agentVersionId, long skillPackageId, int skillVersion)
        => new() { AgentVersionId = agentVersionId, SkillPackageId = skillPackageId, SkillVersion = skillVersion };
}
