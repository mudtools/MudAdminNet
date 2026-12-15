namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 智能体版本与技能版本关系的唯一写入端口（<c>ai_agent_skill_ref</c>）。
/// 引用即「技能版本 ID」：绑定时冻结到具体一行，运行期按 ID 精确命中。
/// </summary>
public interface IAiAgentSkillStore
{
    Task EnsureSchemaAsync(CancellationToken ct = default);

    /// <summary>读取版本绑定的技能版本 ID（升序）。</summary>
    Task<IReadOnlyList<AiAgentSkillBinding>> GetBindingsAsync(long versionId, CancellationToken ct = default);

    /// <summary>批量读取多个版本的技能版本 ID。</summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<AiAgentSkillBinding>>> GetBindingsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default);

    /// <summary>替换草稿版本的技能引用：校验草稿存在、版本存在且父技能未删除并已启用。</summary>
    Task ReplaceRefsAsync(long versionId, IEnumerable<long> skillVersionIds, CancellationToken ct = default);

    /// <summary>复制来源版本的技能引用到目标草稿版本（失效目标给出明确中文错误）。</summary>
    Task CopyRefsAsync(long sourceVersionId, long targetVersionId, CancellationToken ct = default);

    /// <summary>技能版本被多少「活动引用」（草稿 + 已发布智能体版本）引用。</summary>
    Task<int> CountActiveReferencesAsync(long skillVersionId, CancellationToken ct = default);

    /// <summary>技能版本的全部引用（含归档，供管理端展示）。</summary>
    Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesAsync(long skillVersionId,
        CancellationToken ct = default);

    /// <summary>批量读取技能版本的全部引用（含归档）。</summary>
    Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesBySkillVersionIdsAsync(
        IReadOnlyCollection<long> skillVersionIds, CancellationToken ct = default);

    /// <summary>批量读取技能版本的活动引用（仅草稿 + 已发布智能体版本），供停用/删除保护。</summary>
    Task<IReadOnlyList<AiSkillReferenceItem>> ListActiveReferencesBySkillVersionIdsAsync(
        IReadOnlyCollection<long> skillVersionIds, CancellationToken ct = default);
}

/// <summary>技能引用绑定：指向一个具体的技能版本行。</summary>
public sealed record AiAgentSkillBinding(long SkillVersionId);

/// <summary>技能引用影响面条目（含绑定技能版本号与智能体版本状态）。</summary>
public sealed record AiSkillReferenceItem(
    long AgentId,
    string AgentName,
    string? AgentKey,
    long AgentVersionId,
    int VersionNo,
    string Status,
    long SkillVersionId,
    int SkillVersionNo);
