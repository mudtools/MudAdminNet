using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>MCP 服务仓储端口；名称唯一性包含逻辑删除墓碑，更新与删除使用 Version CAS。</summary>
public interface ISysAiMcpServerRepository
{
    Task<SysAiMcpServer?> GetAsync(long id, CancellationToken ct = default);

    Task<SysAiMcpServer?> GetForUpdateAsync(long id, CancellationToken ct = default);

    Task<bool> ExistsByNameAsync(string name, long? excludeId = null, CancellationToken ct = default);

    Task<IReadOnlyList<SysAiMcpServer>> ListEnabledAsync(CancellationToken ct = default);

    Task AddAsync(SysAiMcpServer entity, CancellationToken ct = default);

    Task<bool> UpdateAsync(SysAiMcpServer entity, CancellationToken ct = default);

    Task<bool> DeleteAsync(SysAiMcpServer entity, CancellationToken ct = default);
}
