using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 提示词引用读模型（docs/需求说明-05-AI.md）：<b>派生视图</b>——解析智能体配置 JSON 得到引用，
/// 不建关系表（配置 JSON 已是唯一真相，再建表会造出第二真相）。
/// <para>
/// 一次 join 读「版本 + 智能体」，在内存中按 promptKey 归并；畸形 JSON 跳过并记 Warning，绝不抛。
/// 不做缓存：单页解析行数 = 智能体数 × 版本数，仅在 P95 &gt; 20ms 时再引入缓存（附录 B-5）。
/// </para>
/// </summary>
public sealed partial class AiPromptReferenceReader(IFreeSql fsql, ILogger<AiPromptReferenceReader> logger)
    : IAiPromptReferenceReader
{
    public async Task<IReadOnlyDictionary<string, AiPromptReferenceSummary>> GetSummariesAsync(
        IReadOnlyCollection<string> promptKeys, CancellationToken ct = default)
    {
        var keys = NormalizeKeys(promptKeys);
        if (keys.Length == 0)
        {
            return new Dictionary<string, AiPromptReferenceSummary>(StringComparer.Ordinal);
        }

        var rows = await LoadRowsAsync(ct);
        var currentVersions = await LoadCurrentVersionsAsync(keys, ct);

        return keys.ToDictionary(key => key,
            key => BuildSummary(rows.Where(row => string.Equals(row.PromptKey, key, StringComparison.Ordinal)),
                currentVersions.GetValueOrDefault(key)), StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<AiPromptReferenceItem>> GetReferencesAsync(string promptKey,
        CancellationToken ct = default)
    {
        var key = promptKey?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            return [];
        }

        var rows = (await LoadRowsAsync(ct))
            .Where(row => string.Equals(row.PromptKey, key, StringComparison.Ordinal))
            .ToArray();
        // 草稿优先（用户下一步要处理的就是它们），其次已发布，最后归档
        return rows
            .OrderBy(row => row.Scope == AiPromptReferenceScopes.Draft ? 0 : row.Scope == AiPromptReferenceScopes.Published ? 1 : 2)
            .ThenBy(row => row.AgentKey, StringComparer.Ordinal)
            .Select(row => new AiPromptReferenceItem(row.AgentId, row.AgentKey, row.AgentName, row.Scope,
                row.PinnedVersion))
            .ToArray();
    }

    private static AiPromptReferenceSummary BuildSummary(IEnumerable<ReferenceRow> rows, int? currentVersion)
    {
        var items = rows.ToArray();
        var drafts = items.Where(row => row.Scope == AiPromptReferenceScopes.Draft).ToArray();
        // 「锁定旧版本」= 草稿明确锁定了一个版本，且与提示词当前版本不同 → 该草稿下次发布必然冲突
        var stale = drafts.Count(row => row.PinnedVersion is { } pinned
                                        && (currentVersion is null || pinned != currentVersion));
        var published = items.Count(row => row.Scope is AiPromptReferenceScopes.Published
            or AiPromptReferenceScopes.Archived);
        return new AiPromptReferenceSummary(drafts.Length, stale, published);
    }

    /// <summary>一次性读取全部智能体版本的提示词引用（发布/归档取冻结正文，草稿取锁定版本）。</summary>
    private async Task<IReadOnlyList<ReferenceRow>> LoadRowsAsync(CancellationToken ct)
    {
        // 停用智能体的版本同样计入：重新启用后不应出现「未引用却删不掉」或相反的静默失效
        var raw = await fsql.Select<SysAiAgentVersion, SysAiAgent>()
            .InnerJoin((version, agent) => version.AgentId == agent.Id)
            .ToListAsync((version, agent) => new
            {
                AgentId = agent.Id,
                agent.AgentKey,
                AgentName = agent.Name,
                version.Status,
                version.ConfigJson
            }, ct);

        var rows = new List<ReferenceRow>(raw.Count);
        var malformed = 0;
        foreach (var item in raw)
        {
            var scope = item.Status switch
            {
                SysAiAgentVersion.Draft => AiPromptReferenceScopes.Draft,
                SysAiAgentVersion.Published => AiPromptReferenceScopes.Published,
                SysAiAgentVersion.Archived => AiPromptReferenceScopes.Archived,
                _ => null
            };
            if (scope is null)
            {
                continue;
            }

            if (!AiAgentConfigCodec.TryGetPromptReference(item.ConfigJson, out var promptKey, out var pinned))
            {
                malformed++;
                continue;
            }

            rows.Add(new ReferenceRow(item.AgentId, item.AgentKey, item.AgentName, scope, promptKey, pinned));
        }

        if (malformed > 0)
        {
            Log.LogMalformedConfig(logger, malformed);
        }

        return rows;
    }

    private async Task<IReadOnlyDictionary<string, int?>> LoadCurrentVersionsAsync(string[] keys,
        CancellationToken ct)
    {
        var rows = await fsql.Select<SysAiPrompt>()
            .Where(prompt => keys.Contains(prompt.PromptKey))
            .ToListAsync(prompt => new { prompt.PromptKey, prompt.Version }, ct);
        return rows.ToDictionary(row => row.PromptKey, row => row.Version, StringComparer.Ordinal);
    }

    private static string[] NormalizeKeys(IReadOnlyCollection<string> promptKeys)
        => promptKeys.Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private sealed record ReferenceRow(long AgentId, string AgentKey, string AgentName, string Scope,
        string PromptKey, int? PinnedVersion);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "提示词引用统计跳过 {Count} 条无法解析的智能体版本配置（畸形 JSON）")]
        public static partial void LogMalformedConfig(ILogger logger, int count);
    }
}
