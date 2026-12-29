using FreeSql;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Application.AI.Ports;
namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>智能体版本与 MCP 服务的引用存储；写操作复用调用方事务，不另开事务。</summary>
public sealed class AiAgentMcpStore(IFreeSql fsql, IIdGenerator idGenerator) : IAiAgentMcpStore
{
    public Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        fsql.CodeFirst.SyncStructure<SysAiAgentMcpRef>();
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<long>> GetServerIdsAsync(long versionId, CancellationToken ct = default)
        => await fsql.Select<SysAiAgentMcpRef>()
            .Where(a => a.AgentVersionId == versionId)
            .OrderBy(a => a.McpServerId)
            .ToListAsync(a => a.McpServerId, ct);

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> GetServerIdsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default)
    {
        var ids = versionIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, IReadOnlyList<long>>();
        }
        var rows = await fsql.Select<SysAiAgentMcpRef>()
            .Where(a => ids.Contains(a.AgentVersionId))
            .OrderBy(a => a.AgentVersionId).OrderBy(a => a.McpServerId)
            .ToListAsync(ct);
        return rows.GroupBy(a => a.AgentVersionId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<long>)group.Select(row => row.McpServerId).ToArray());
    }

    public async Task ReplaceServerRefsAsync(long versionId, IEnumerable<long> serverIds,
        CancellationToken ct = default)
    {
        var versionExists = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == versionId && a.Status == SysAiAgentVersion.Draft)
            .AnyAsync(ct);
        if (!versionExists)
        {
            throw new DomainException("只有草稿版本可以修改 MCP 服务引用");
        }
        var ids = serverIds.Distinct().Order().ToArray();
        await LockAndValidateServersAsync(ids, requireEnabled: true, ct);
        await fsql.Delete<SysAiAgentMcpRef>().Where(a => a.AgentVersionId == versionId)
            .ExecuteAffrowsAsync(ct);
        if (ids.Length > 0)
        {
            await fsql.Insert(ids.Select(id =>
                    SysAiAgentMcpRef.Create(versionId, id, idGenerator.NextId())).ToList())
                .ExecuteAffrowsAsync(ct);
        }
    }

    private async Task LockAndValidateServersAsync(IReadOnlyList<long> ids, bool requireEnabled,
        CancellationToken ct)
    {
        foreach (var id in ids)
        {
            var server = await fsql.Select<SysAiMcpServer>().Where(a => a.Id == id).ForUpdate().FirstAsync(ct);
            if (server is null || requireEnabled && server.Status != SystemConstants.Normal)
            {
                throw new DomainException(requireEnabled
                    ? "MCP 服务不存在或已停用，无法保存智能体引用"
                    : "MCP 服务不存在，无法复制智能体引用");
            }
        }
    }

    public async Task CopyServerRefsAsync(long sourceVersionId, long targetVersionId,
        CancellationToken ct = default)
    {
        var versions = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == sourceVersionId || a.Id == targetVersionId)
            .ToListAsync(a => a.Id, ct);
        if (!versions.Contains(sourceVersionId) || !versions.Contains(targetVersionId))
        {
            throw new DomainException("智能体版本不存在，无法复制 MCP 服务引用");
        }
        var ids = await GetServerIdsAsync(sourceVersionId, ct);
        await LockAndValidateServersAsync(ids, requireEnabled: false, ct);
        var targetIsDraft = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == targetVersionId && a.Status == SysAiAgentVersion.Draft)
            .AnyAsync(ct);
        if (!targetIsDraft)
        {
            throw new DomainException("只有草稿版本可以修改 MCP 服务引用");
        }
        await fsql.Delete<SysAiAgentMcpRef>().Where(a => a.AgentVersionId == targetVersionId)
            .ExecuteAffrowsAsync(ct);
        if (ids.Count > 0)
        {
            await fsql.Insert(ids.Select(id =>
                    SysAiAgentMcpRef.Create(targetVersionId, id, idGenerator.NextId())).ToList())
                .ExecuteAffrowsAsync(ct);
        }
    }

    public Task<bool> HasReferencesAsync(long serverId, CancellationToken ct = default)
        => fsql.Select<SysAiAgentMcpRef>().Where(a => a.McpServerId == serverId).AnyAsync(ct);
}
