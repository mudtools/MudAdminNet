using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;

namespace MudAdmin.AI.Middleware;

/// <summary>动态检索候选：授权裁剪后的工具条目快照（函数本体随候选保留，挂载时直接复用）。</summary>
internal sealed record AiDynamicToolCandidate(
    AiToolDescriptor Descriptor,
    AIFunction Function);

/// <summary>
/// 动态工具检索状态：候选集来自「模型能力 ∩ 快照声明 ∩ 用户授权 ∩ 预算」裁剪后的目录，
/// 候选数超过阈值才启用；命中结果写入跨尝试共享的挂载清单。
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

    /// <summary>按查询词检索候选（名称/描述包含，忽略大小写），最多返回 <paramref name="limit"/> 条。</summary>
    public IReadOnlyList<AiDynamicToolCandidate> Search(string query, int limit)
    {
        if (string.IsNullOrWhiteSpace(query) || limit <= 0)
        {
            return [];
        }

        var matches = new List<AiDynamicToolCandidate>();
        foreach (var candidate in Candidates)
        {
            if (matches.Count >= limit)
            {
                break;
            }

            if (candidate.Descriptor.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (candidate.Descriptor.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                matches.Add(candidate);
            }
        }

        return matches;
    }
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
            "按关键词检索当前可用工具的名称与用途；命中后可按需挂载到本轮后续调用。",
            "平台", "meta:search_tools", RequiresGrant: false, WritesData: false);
        var function = AIFunctionFactory.Create((string query) => SearchAsync(state, query),
            SearchToolsFunctionName, descriptor.Description);
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(new[] { new AiToolFunction(descriptor, function) });
    }

    /// <inheritdoc />
    public IReadOnlyList<AiToolDescriptor> ContributeToolInfos(AiTurnToolsetRequest request) => [];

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
