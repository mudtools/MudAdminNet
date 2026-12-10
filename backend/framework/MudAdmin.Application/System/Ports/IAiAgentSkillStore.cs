namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 智能体版本与技能包关系的唯一写入端口（<c>ai_agent_skill_ref</c>）；
/// 与知识库 / MCP / 子智能体引用同口径：替换与复制共享调用方事务，读取按发布版本回填。
/// </summary>
public interface IAiAgentSkillStore
{
    Task EnsureSchemaAsync(CancellationToken ct = default);

    /// <summary>读取版本绑定的技能包引用（含绑定时刻冻结的技能版本，按技能包 ID 升序）。</summary>
    Task<IReadOnlyList<AiAgentSkillBinding>> GetBindingsAsync(long versionId, CancellationToken ct = default);

    /// <summary>批量读取多个版本的技能包引用。</summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<AiAgentSkillBinding>>> GetBindingsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default);

    /// <summary>
    /// 替换草稿版本的技能包引用：校验草稿存在、技能包存在且未删除，并按技能包当前版本冻结。
    /// </summary>
    Task ReplaceRefsAsync(long versionId, IEnumerable<long> skillPackageIds, CancellationToken ct = default);

    /// <summary>复制来源版本的技能包引用到目标草稿版本（沿用来源冻结的技能版本）。</summary>
    Task CopyRefsAsync(long sourceVersionId, long targetVersionId, CancellationToken ct = default);

    /// <summary>技能包是否被任意智能体版本引用（删除前保护）。</summary>
    Task<bool> HasReferencesAsync(long skillPackageId, CancellationToken ct = default);
}

/// <summary>技能包引用绑定：技能包 ID + 绑定时冻结的技能版本。</summary>
public sealed record AiAgentSkillBinding(long SkillPackageId, int SkillVersion);
