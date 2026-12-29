using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;

namespace MudAdmin.AI.Middleware;

/// <summary>动态检索候选：授权裁剪后的工具条目快照（函数本体随候选保留，挂载时直接复用）。</summary>
internal sealed record AiDynamicToolCandidate(
    AiToolDescriptor Descriptor,
    AIFunction Function);

/// <summary>
/// 动态工具检索状态：候选集来自「模型能力 ∩ 快照声明 ∩ 用户授权」裁剪后的目录（刻意不做工具数预算裁剪，
/// 否则被裁工具在本轮无从找回）；候选数超过阈值才启用，命中结果写入跨尝试共享的挂载清单。
/// </summary>
internal sealed class AiDynamicToolSearchState(
    int threshold,
    IReadOnlyList<AiDynamicToolCandidate> candidates,
    List<string> mountedToolKeys)
{
    public int Threshold { get; } = Math.Max(1, threshold);

    public bool Enabled => Candidates.Count > Threshold;

    public IReadOnlyList<AiDynamicToolCandidate> Candidates { get; } = candidates;

    /// <summary>已挂载工具键（跨模型尝试共享，去重）。</summary>
    public List<string> MountedToolKeys { get; } = mountedToolKeys;

    /// <summary>
    /// 按查询词在授权候选集内检索：支持 <c>select:name1,name2</c> 精确选择、<c>+词</c> 必含过滤、
    /// 空白/符号分词与中文二元切分加权打分；结果条数封顶 MaxResultsPerSearch。
    /// </summary>
    public IReadOnlyList<AiDynamicToolCandidate> Search(string query, int limit)
    {
        if (string.IsNullOrWhiteSpace(query) || limit <= 0)
        {
            return [];
        }

        var cap = Math.Min(limit, DynamicToolSearchMiddleware.MaxResultsPerSearch);
        var trimmed = query.Trim();
        if (trimmed.StartsWith("select:", StringComparison.OrdinalIgnoreCase))
        {
            return SearchByNames(trimmed[7..], cap);
        }

        var required = new List<string>();
        var optionalTokens = TokenizeQuery(trimmed);
        foreach (var raw in SplitRawTerms(trimmed))
        {
            if (raw.StartsWith('+') && raw.Length > 1)
            {
                required.Add(raw[1..].ToLowerInvariant());
            }
        }

        var scored = new List<(AiDynamicToolCandidate Candidate, int Score)>();
        foreach (var candidate in Candidates)
        {
            var descriptor = candidate.Descriptor;
            var name = descriptor.Name.ToLowerInvariant();
            var toolKey = descriptor.ToolKey.ToLowerInvariant();
            var description = (descriptor.Description ?? string.Empty).ToLowerInvariant();

            if (required.Count > 0 && required.Any(term => !name.Contains(term, StringComparison.Ordinal)
                    && !toolKey.Contains(term, StringComparison.Ordinal)
                    && !description.Contains(term, StringComparison.Ordinal)))
            {
                continue;
            }

            var score = 0;
            foreach (var token in optionalTokens)
            {
                if (name == token)
                {
                    score += 24;
                }
                else
                {
                    if (name.Contains(token, StringComparison.Ordinal))
                    {
                        score += name.StartsWith(token, StringComparison.Ordinal) ? 8 : 6;
                    }

                    if (toolKey.Contains(token, StringComparison.Ordinal))
                    {
                        score += 4;
                    }

                    if (description.Contains(token, StringComparison.Ordinal))
                    {
                        score += 2;
                    }
                }
            }

            if (optionalTokens.Count == 0 || score > 0)
            {
                scored.Add((candidate, score));
            }
        }

        return scored
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Candidate.Descriptor.Name, StringComparer.OrdinalIgnoreCase)
            .Take(cap)
            .Select(item => item.Candidate)
            .ToArray();
    }

    private List<AiDynamicToolCandidate> SearchByNames(string rawNames, int cap)
    {
        var names = rawNames.Split([',', '，', ';', ' ', '\t', '\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = new List<AiDynamicToolCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (result.Count >= cap)
            {
                break;
            }

            var found = Candidates.FirstOrDefault(candidate =>
                string.Equals(candidate.Descriptor.Name, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Descriptor.ToolKey, name, StringComparison.OrdinalIgnoreCase));
            if (found is not null && seen.Add(found.Descriptor.ToolKey))
            {
                result.Add(found);
            }
        }

        return result;
    }

    private static string[] SplitRawTerms(string query)
        => query.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    private static List<string> TokenizeQuery(string query)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        var currentCjk = false;

        void Flush()
        {
            if (current.Length == 0)
            {
                return;
            }

            var word = current.ToString().ToLowerInvariant();
            if (currentCjk)
            {
                if (word.Length == 1 || (word.Length >= 2 && word.Length <= 8))
                {
                    tokens.Add(word);
                }

                for (var i = 0; i + 1 < word.Length; i++)
                {
                    tokens.Add(word.Substring(i, 2));
                }
            }
            else
            {
                tokens.Add(word);
            }

            current.Clear();
        }

        foreach (var ch in query)
        {
            var isCjk = IsCjk(ch);
            if (!char.IsLetterOrDigit(ch))
            {
                Flush();
                continue;
            }

            if (current.Length > 0 && isCjk != currentCjk)
            {
                Flush();
            }

            currentCjk = isCjk;
            current.Append(ch);
        }

        Flush();
        return tokens.Distinct(StringComparer.Ordinal).ToList();
    }

    private static bool IsCjk(char ch) => ch is >= '\u4e00' and <= '\u9fff';
}

/// <summary>
/// 动态工具检索中间件：工具数超阈值时贡献 <c>search_tools</c> 元工具（无授权键、受预算约束），
/// 模型检索命中后把工具键写入跨尝试共享的挂载清单，后续尝试装配时并入可调用集。
/// 检索范围严格限定在授权后的候选集内，不绕过快照声明与角色授权。
/// </summary>
internal sealed class DynamicToolSearchMiddleware : IToolContributor
{
    /// <summary>元工具名（契约常量，前端/评测共用）。</summary>
    public const string SearchToolsFunctionName = "search_tools";

    /// <summary>单次检索返回上限，避免把整个工具库倒给模型。</summary>
    public const int MaxResultsPerSearch = 20;

    public int Order => 700;

    /// <inheritdoc />
    public Task<IReadOnlyList<AiToolFunction>> ContributeToolsAsync(AiTurnToolsetRequest request,
        AiTurnAttemptScope attemptScope, CancellationToken ct)
    {
        var state = attemptScope.DynamicSearch;
        if (state is null || !state.Enabled)
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>(Array.Empty<AiToolFunction>());
        }

        var descriptor = new AiToolDescriptor(SearchToolsFunctionName, "工具检索",
            "检索当前可用工具：支持关键词分词与中文二元匹配、+词 必含过滤、select:名称1,名称2 精确挂载；命中后可按需挂载到本轮后续调用。",
            "平台", "meta:search_tools", RequiresGrant: false,
            Capability: AiToolCapability.ReadOnly);
        var function = AIFunctionFactory.Create((string query) => SearchAsync(state, query),
            SearchToolsFunctionName, descriptor.Description);
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(new[] { new AiToolFunction(descriptor, function) });
    }

    private static string SearchAsync(AiDynamicToolSearchState state, string query)
    {
        var matches = state.Search(query, MaxResultsPerSearch);
        if (matches.Count == 0)
        {
            return AiToolErrorEnvelope.Error("tool_search_empty", "未检索到匹配的工具，请换关键词后重试");
        }

        var fresh = new List<object>();
        foreach (var match in matches)
        {
            if (!state.MountedToolKeys.Contains(match.Descriptor.ToolKey))
            {
                state.MountedToolKeys.Add(match.Descriptor.ToolKey);
                AiToolMetrics.DynamicMount.Add(1,
                    new KeyValuePair<string, object?>("tool", match.Descriptor.ToolKey));
            }

            // 只回传本次命中的工具；已挂载过的工具不重复计数，但仍告知模型其处于可用状态
            fresh.Add(new
            {
                name = match.Descriptor.Name,
                tool_key = match.Descriptor.ToolKey,
                description = match.Descriptor.Description,
                writes_data = match.Descriptor.WritesData
            });
        }

        return AiToolErrorEnvelope.Serialize(new { tools = fresh });
    }
}
