namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 智能体版本与技能包关系的唯一写入端口（<c>ai_agent_skill_ref</c>）。
/// 引用即「技能版本行 ID」：绑定时冻结到具体一行，运行期按 ID 精确命中，不再单列存储版本号
/// （技能包表自身为版本行模型，见 <c>sys_ai_skill_package.uk_sys_ai_skill_package_name_version</c>）。
/// </summary>
public interface IAiAgentSkillStore
{
    Task EnsureSchemaAsync(CancellationToken ct = default);

    /// <summary>读取版本绑定的技能包 ID（升序）。</summary>
    Task<IReadOnlyList<AiAgentSkillBinding>> GetBindingsAsync(long versionId, CancellationToken ct = default);

    /// <summary>批量读取多个版本的技能包 ID。</summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<AiAgentSkillBinding>>> GetBindingsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default);

    /// <summary>替换草稿版本的技能包引用：校验草稿存在、技能包存在、未删除且<b>已启用</b>。</summary>
    Task ReplaceRefsAsync(long versionId, IEnumerable<long> skillPackageIds, CancellationToken ct = default);

    /// <summary>复制来源版本的技能包引用到目标草稿版本。</summary>
    Task CopyRefsAsync(long sourceVersionId, long targetVersionId, CancellationToken ct = default);

    /// <summary>技能包被多少个智能体版本引用（删除 / 停用前保护）。</summary>
    Task<int> CountReferencesAsync(long skillPackageId, CancellationToken ct = default);

    /// <summary>引用影响面明细（智能体名 + 版本号 + 版本状态），供管理端展示。</summary>
    Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesAsync(long skillPackageId, CancellationToken ct = default);

    /// <summary>批量引用影响面：按一组技能版本行 ID（<c>SkillPackageId IN (...)</c>）一次查询，供整包治理用。</summary>
    Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesBySkillIdsAsync(
        IReadOnlyCollection<long> skillPackageIds, CancellationToken ct = default);
}

/// <summary>技能包引用绑定：指向一个具体的技能版本行。</summary>
public sealed record AiAgentSkillBinding(long SkillPackageId);

/// <summary>技能包引用影响面条目（智能体维度聚合展示的最小信息）。</summary>
public sealed record AiSkillReferenceItem(long AgentId, string AgentName, int VersionNo, string Status);
