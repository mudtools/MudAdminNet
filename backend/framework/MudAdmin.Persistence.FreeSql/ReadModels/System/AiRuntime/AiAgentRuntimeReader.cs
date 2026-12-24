using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 已发布智能体运行时读取器。只依赖资产表与归一知识/MCP 关系表，不解析聊天、MCP 连接或模型凭据。
/// 快照哈希不匹配时拒绝返回损坏数据，避免把被篡改的正文交给执行端。
/// <para>
/// 适用端过滤在 SQL 侧用 <c>LIKE</c> 粗筛 + 内存精确判定：<c>visible_domains</c> 是固定枚举的逗号串
/// （admin/biz/app 互不为子串），粗筛不会误命中；不依赖各数据库的数组/JSON 函数，保持方言无关。
/// </para>
/// </summary>
public sealed class AiAgentRuntimeReader(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore skillStore)
    : IAiAgentRuntimeReader
{
    public Task<AiPublishedAgent?> GetAsync(long agentId, CancellationToken ct = default)
        => GetCoreAsync(a => a.Id == agentId, null, ct);

    public Task<AiPublishedAgent?> GetAsync(long agentId, string? domain, CancellationToken ct = default)
        => GetCoreAsync(a => a.Id == agentId, NormalizeDomain(domain), ct);

    public Task<AiPublishedAgent?> GetByKeyAsync(string agentKey, CancellationToken ct = default)
    {
        var key = SysAiAgent.NormalizeKey(agentKey);
        return GetCoreAsync(a => a.AgentKey == key, null, ct);
    }

    public Task<AiPublishedAgent?> GetByKeyAsync(string agentKey, string? domain, CancellationToken ct = default)
    {
        var key = SysAiAgent.NormalizeKey(agentKey);
        return GetCoreAsync(a => a.AgentKey == key, NormalizeDomain(domain), ct);
    }

    public async Task<IReadOnlyList<AiPublishedAgent>> ListPublishedAsync(CancellationToken ct = default)
    {
        var pairs = await LoadActivePublishedAsync(_ => true, null, ct);
        return await MapAsync(pairs, ct);
    }

    public async Task<IReadOnlyList<AiPublishedAgent>> ListPublishedAsync(string? domain,
        CancellationToken ct = default)
    {
        var pairs = await LoadActivePublishedAsync(_ => true, NormalizeDomain(domain), ct);
        return await MapAsync(pairs, ct);
    }

    public async Task<IReadOnlyList<AiPublishedAgent>> ListPublishedByIdsAsync(IReadOnlyCollection<long> agentIds,
        string? domain, CancellationToken ct = default)
    {
        var ids = agentIds?.Distinct().ToArray() ?? [];
        if (ids.Length == 0)
        {
            return [];
        }

        var pairs = await LoadActivePublishedAsync(a => ids.Contains(a.Id), NormalizeDomain(domain), ct);
        return await MapAsync(pairs, ct);
    }

    /// <summary>空域名按管理端处理：绝不解释为"全部可见"。</summary>
    private static string NormalizeDomain(string? domain)
        => string.IsNullOrWhiteSpace(domain)
            ? AiAgentDomains.Admin
            : domain.Trim().ToLowerInvariant();

    public async Task<AiPublishedAgent?> GetDraftAsync(long agentVersionId, CancellationToken ct = default)
    {
        var version = await fsql.Select<SysAiAgentVersion>()
            .Where(v => v.Id == agentVersionId && v.Status == SysAiAgentVersion.Draft)
            .FirstAsync(ct);
        if (version is null)
        {
            return null;
        }

        // 草稿预览不套用资产启停/适用端过滤：配置页调试的对象由调用方权限守护（ai:agent:edit）。
        var agent = await fsql.Select<SysAiAgent>().Where(a => a.Id == version.AgentId).FirstAsync(ct);
        if (agent is null)
        {
            return null;
        }

        var items = await MapAsync([(agent, version)], ct);
        return items.Count == 0 ? null : items[0];
    }

    /// <summary>
    /// 按已发布版本 ID 读取快照：用于评测集按其绑定的历史发布版本复现被测行为。
    /// 不做资产启停/适用端过滤（执行侧权限由 ai:eval:* 守护），状态必须为已发布。
    /// </summary>
    public async Task<AiPublishedAgent?> GetPublishedVersionAsync(long agentVersionId,
        CancellationToken ct = default)
    {
        var version = await fsql.Select<SysAiAgentVersion>()
            .Where(v => v.Id == agentVersionId && v.Status == SysAiAgentVersion.Published)
            .FirstAsync(ct);
        if (version is null)
        {
            return null;
        }

        var agent = await fsql.Select<SysAiAgent>().Where(a => a.Id == version.AgentId).FirstAsync(ct);
        if (agent is null)
        {
            return null;
        }

        var items = await MapAsync([(agent, version)], ct);
        return items.Count == 0 ? null : items[0];
    }

    private async Task<AiPublishedAgent?> GetCoreAsync(
        Expression<Func<SysAiAgent, bool>> agentPredicate, string? domain, CancellationToken ct)
    {
        var pairs = await LoadActivePublishedAsync(agentPredicate, domain, ct);
        var items = await MapAsync(pairs, ct);
        return items.Count == 0 ? null : items[0];
    }

    private async Task<List<(SysAiAgent Agent, SysAiAgentVersion Version)>> LoadActivePublishedAsync(
        Expression<Func<SysAiAgent, bool>> agentPredicate, string? domain, CancellationToken ct)
    {
        var select = fsql.Select<SysAiAgent>()
            .Where(a => a.Status == SystemConstants.Normal)
            .Where(agentPredicate);
        if (domain is not null)
        {
            // LIKE 粗筛（Comma 串包含判定），精确判定在内存完成
            var token = domain;
            select = select.Where(a => a.VisibleDomains.Contains(token));
        }

        var agents = await select.ToListAsync(ct);
        if (domain is not null)
        {
            agents = agents.Where(agent => agent.AllowsDomain(domain)).ToList();
        }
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
        List<(SysAiAgent Agent, SysAiAgentVersion Version)> pairs, CancellationToken ct)
    {
        if (pairs.Count == 0)
        {
            return [];
        }
        var versionIds = pairs.Select(pair => pair.Version.Id).ToArray();
        var refs = await knowledgeStore.GetIdsByVersionsAsync(versionIds, ct);
        var mcpRefs = await mcpStore.GetServerIdsByVersionsAsync(versionIds, ct);
        var subAgentRefs = await subAgentStore.GetSubAgentIdsByVersionsAsync(versionIds, ct);
        var skillRefs = await LoadSkillRefsAsync(versionIds, ct);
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
                    ? mcpServerIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray() : [],
                subAgentRefs.TryGetValue(version.Id, out var subAgentIds) ? subAgentIds : [],
                skillRefs.TryGetValue(version.Id, out var skillIds) ? skillIds : [],
                SplitDomains(agent.VisibleDomains),
                agent.Icon);
        }).ToList();
    }

    private static HashSet<string> SplitDomains(string? visibleDomains)
        => string.IsNullOrWhiteSpace(visibleDomains)
            ? [with(StringComparer.Ordinal), AiAgentDomains.Admin]
            : visibleDomains.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);

    public async Task<IReadOnlySet<long>> ListPendingDraftAgentIdsAsync(
        IReadOnlyCollection<long> agentIds, CancellationToken ct = default)
    {
        if (agentIds.Count == 0)
        {
            return new HashSet<long>();
        }
        var ids = agentIds.Distinct().ToArray();
        var versions = await fsql.Select<SysAiAgentVersion>()
            .Where(v => ids.Contains(v.AgentId)
                && (v.Status == SysAiAgentVersion.Published || v.Status == SysAiAgentVersion.Draft))
            .ToListAsync(ct);
        var versionIds = versions.Select(v => v.Id).ToArray();
        var refs = await knowledgeStore.GetIdsByVersionsAsync(versionIds, ct);
        var mcpRefs = await mcpStore.GetServerIdsByVersionsAsync(versionIds, ct);
        var subAgentRefs = await subAgentStore.GetSubAgentIdsByVersionsAsync(versionIds, ct);
        var skillRefs = await LoadSkillRefsAsync(versionIds, ct);
        var pending = new HashSet<long>();
        foreach (var group in versions.GroupBy(v => v.AgentId))
        {
            var published = group.FirstOrDefault(v => v.Status == SysAiAgentVersion.Published);
            var draft = group.Where(v => v.Status == SysAiAgentVersion.Draft)
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault();
            if (published is null || draft is null)
            {
                continue;
            }
            if (HasPendingChange(draft, published, refs, mcpRefs, subAgentRefs, skillRefs))
            {
                pending.Add(group.Key);
            }
        }
        return pending;
    }

    /// <summary>技能引用批量读取（版本行 ID）；未启用 AI 资产时由 Null 实现返回空集合。</summary>
    private async Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> LoadSkillRefsAsync(
        long[] versionIds, CancellationToken ct)
    {
        var bindings = await skillStore.GetBindingsByVersionsAsync(versionIds, ct);
        return bindings.ToDictionary(pair => pair.Key,
            pair => (IReadOnlyList<long>)pair.Value.Select(binding => binding.SkillVersionId).ToArray());
    }

    /// <summary>
    /// 草稿与已发布快照是否语义不同：用版本对比同一口径（正文、参数、技能、知识库、MCP 任一变化都算）。
    /// 草稿 JSON 与快照 JSON 结构不同（后者已冻结正文），因此不能直接比哈希。
    /// </summary>
    private static bool HasPendingChange(SysAiAgentVersion draft, SysAiAgentVersion published,
        IReadOnlyDictionary<long, IReadOnlyList<long>> refs,
        IReadOnlyDictionary<long, IReadOnlyList<long>> mcpRefs,
        IReadOnlyDictionary<long, IReadOnlyList<long>> subAgentRefs,
        IReadOnlyDictionary<long, IReadOnlyList<long>> skillRefs)
    {
        static IReadOnlyList<long> Ids(IReadOnlyDictionary<long, IReadOnlyList<long>> source, long versionId)
            => source.TryGetValue(versionId, out var list) ? list : [];

        static IReadOnlyList<string> ServerIds(IReadOnlyDictionary<long, IReadOnlyList<long>> source, long versionId)
            => [.. Ids(source, versionId).Select(id => id.ToString(CultureInfo.InvariantCulture))];

        try
        {
            return AiAgentConfigComparer.CompareVersions(published.ConfigJson, draft.ConfigJson,
                new AiAgentVersionRefs(Ids(refs, published.Id), ServerIds(mcpRefs, published.Id),
                    Ids(subAgentRefs, published.Id), Ids(skillRefs, published.Id)),
                new AiAgentVersionRefs(Ids(refs, draft.Id), ServerIds(mcpRefs, draft.Id),
                    Ids(subAgentRefs, draft.Id), Ids(skillRefs, draft.Id))).Count > 0;
        }
        catch (Exception ex) when (ex is ServiceException or JsonException)
        {
            // 草稿损坏按"有未发布改动"暴露给管理员处理，不阻断已发布快照读取
            return true;
        }
    }
}
