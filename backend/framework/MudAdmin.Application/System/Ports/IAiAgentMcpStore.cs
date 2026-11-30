namespace MudAdmin.Application.System.Ports;

/// <summary>智能体版本与 MCP 服务关系的唯一写入端口；替换与复制共享调用方事务。</summary>
public interface IAiAgentMcpStore
{
    Task EnsureSchemaAsync(CancellationToken ct = default);

    Task<IReadOnlyList<long>> GetServerIdsAsync(long versionId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> GetServerIdsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default);

    Task ReplaceServerRefsAsync(long versionId, IEnumerable<long> serverIds, CancellationToken ct = default);

    Task CopyServerRefsAsync(long sourceVersionId, long targetVersionId, CancellationToken ct = default);

    Task<bool> HasReferencesAsync(long serverId, CancellationToken ct = default);
}
