namespace MudAdmin.Application.AI.Ports;

/// <summary>
/// 智能体版本与子智能体关系的唯一写入端口（<c>ai_agent_sub_agent_ref</c>）；
/// 与 MCP / 知识引用同口径：替换与复制共享调用方事务，读取按发布版本回填。
/// </summary>
public interface IAiAgentSubAgentStore
{
    Task EnsureSchemaAsync(CancellationToken ct = default);

    Task<IReadOnlyList<long>> GetSubAgentIdsAsync(long versionId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> GetSubAgentIdsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default);

    /// <summary>替换草稿版本的子智能体引用（校验草稿存在且目标智能体存在）。</summary>
    Task ReplaceRefsAsync(long versionId, IEnumerable<long> subAgentIds, CancellationToken ct = default);

    /// <summary>复制来源版本的子智能体引用到目标草稿版本。</summary>
    Task CopyRefsAsync(long sourceVersionId, long targetVersionId, CancellationToken ct = default);

    Task<bool> HasReferencesAsync(long subAgentId, CancellationToken ct = default);

    /// <summary>子智能体被哪些活动版本（草稿 / 已发布）引用，供智能体删除保护与提示。</summary>
    Task<IReadOnlyList<AiSubAgentReferenceItem>> ListActiveReferencesAsync(long subAgentId,
        CancellationToken ct = default);
}

/// <summary>子智能体引用方条目：父智能体版本状态为草稿或已发布。</summary>
public sealed record AiSubAgentReferenceItem(
    long AgentId,
    string AgentName,
    string? AgentKey,
    long AgentVersionId,
    int VersionNo,
    string Status);
