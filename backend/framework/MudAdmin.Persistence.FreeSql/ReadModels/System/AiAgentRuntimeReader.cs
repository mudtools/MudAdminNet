using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;

using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 已发布智能体运行时读取器。只依赖资产表与归一知识/MCP 关系表，不解析聊天、MCP 连接或模型凭据。
/// 快照哈希不匹配时拒绝返回损坏数据，避免把被篡改的正文交给执行端。
/// </summary>
public sealed class AiAgentRuntimeReader(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentMcpStore mcpStore)
    : IAiAgentRuntimeReader
{
    public Task<AiPublishedAgent?> GetAsync(long agentId, CancellationToken ct = default)
        => GetCoreAsync(a => a.Id == agentId, ct);

    public async Task<AiPublishedAgent?> GetByKeyAsync(string agentKey, CancellationToken ct = default)
    {
        var key = SysAiAgent.NormalizeKey(agentKey);
        return await GetCoreAsync(a => a.AgentKey == key, ct);
    }

    public async Task<IReadOnlyList<AiPublishedAgent>> ListPublishedAsync(CancellationToken ct = default)
    {
        var pairs = await LoadActivePublishedAsync(_ => true, ct);
        return await MapAsync(pairs, ct);
    }

    private async Task<AiPublishedAgent?> GetCoreAsync(
        Expression<Func<SysAiAgent, bool>> agentPredicate, CancellationToken ct)
    {
        var pairs = await LoadActivePublishedAsync(agentPredicate, ct);
        var items = await MapAsync(pairs, ct);
        return items.Count == 0 ? null : items[0];
    }

    private async Task<List<(SysAiAgent Agent, SysAiAgentVersion Version)>> LoadActivePublishedAsync(
        Expression<Func<SysAiAgent, bool>> agentPredicate, CancellationToken ct)
    {
        var agents = await fsql.Select<SysAiAgent>()
            .Where(a => a.Status == SystemConstants.Normal)
            .Where(agentPredicate)
            .ToListAsync(ct);
        if (agents.Count == 0)
        {
            return [];
        }
        var active = agents.Select(a => a.Id).ToArray();
        var versions = await fsql.Select<SysAiAgentVersion>()
            .Where(v => active.Contains(v.AgentId) && v.Status == SysAiAgentVersion.Published)
            .ToListAsync(ct);
        return agents.SelectMany(agent => versions.Where(v => v.AgentId == agent.Id)
            .Select(version => (agent, version))).ToList();
    }

    private async Task<IReadOnlyList<AiPublishedAgent>> MapAsync(
        IReadOnlyList<(SysAiAgent Agent, SysAiAgentVersion Version)> pairs, CancellationToken ct)
    {
        if (pairs.Count == 0)
        {
            return [];
        }
        var versionIds = pairs.Select(pair => pair.Version.Id).ToArray();
        var refs = await knowledgeStore.GetIdsByVersionsAsync(versionIds, ct);
        var mcpRefs = await mcpStore.GetServerIdsByVersionsAsync(versionIds, ct);
        return pairs.Select(pair =>
        {
            var (agent, version) = pair;
            var expectedHash = AiAgentConfigJson.ComputeHash(version.ConfigJson);
            if (!string.Equals(expectedHash, version.ConfigHash, StringComparison.Ordinal))
            {
                throw new ServiceException($"智能体'{agent.AgentKey}'的发布快照哈希校验失败");
            }
            AiAgentSnapshot config;
            try
            {
                config = AiAgentConfigJson.Deserialize<AiAgentSnapshot>(version.ConfigJson);
            }
            catch (JsonException ex)
            {
                throw new ServiceException($"智能体'{agent.AgentKey}'的发布快照无法解析", ex);
            }
            return new AiPublishedAgent(agent.Id, version.Id, agent.AgentKey, agent.Name, agent.Description,
                version.VersionNo, version.ConfigHash, config,
                refs.TryGetValue(version.Id, out var knowledgeIds) ? knowledgeIds : [],
                mcpRefs.TryGetValue(version.Id, out var mcpServerIds)
                    ? mcpServerIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray() : []);
        }).ToList();
    }
}
