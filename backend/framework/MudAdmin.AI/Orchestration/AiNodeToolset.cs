using System.Globalization;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Middleware;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 节点工具集构建结果：护栏包装后的可见工具、轮级作用域（提案槽位/检索账本）与单轮工具预算。
/// </summary>
internal sealed record AiNodeToolsetBuild(
    IReadOnlyList<AITool> Tools,
    AiTurnToolScope Scope,
    AiToolTurnBudget Budget);

/// <summary>Agent 节点工具装配声明：普通工具模式与白名单、MCP 服务、子智能体与写权限开关。</summary>
internal sealed record AiNodeAgentToolsetSpec(
    string ToolMode,
    IReadOnlyList<string>? ToolNames,
    IReadOnlyList<long>? McpServerIds,
    IReadOnlyList<long>? SubAgentIds,
    bool AllowWriteTools);

/// <summary>
/// 节点执行期工具装配：复用 <see cref="AiToolCatalog"/> 的授权/去重口径与统一护栏，
/// 不新建第二套预算或提案体系。Agent 节点按「普通工具 ∪ MCP ∪ 子智能体」并集挂载，
/// 单工具节点按函数名精确匹配直调（不受 Agent 白名单裁剪影响）。
/// </summary>
internal sealed class AiNodeToolsetBuilder(
    AiToolCatalog toolCatalog,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    AiMiddlewarePipeline middlewarePipeline,
    TimeProvider timeProvider,
    IAiAgentRuntimeReader agentRuntimeReader,
    ICurrentClientDomain clientDomain,
    AiTurnEngine subAgentInvoker)
{
    /// <summary>Agent 节点并集装配：普通工具（含写过滤与白名单）+ 子智能体（Pass A）+ 指定 MCP 服务（Pass B）。</summary>
    public async Task<AiNodeToolsetBuild> BuildForAgentAsync(AiNodeCallContext call,
        AiNodeAgentToolsetSpec spec, AiAutoRunBudget? autoRun, CancellationToken ct)
    {
        var isAll = string.Equals(AiNodeToolModes.Normalize(spec.ToolMode),
            AiNodeToolModes.All, StringComparison.Ordinal);
        var toolNameSet = new HashSet<string>(spec.ToolNames ?? [], StringComparer.Ordinal);
        var subAgents = await ResolveSubAgentsAsync(call, spec.SubAgentIds, ct).ConfigureAwait(false);
        var scope = CreateScope(call);
        var subContext = subAgents.Count > 0
            ? new AiSubAgentCallContext(ParentTurnId: 0, Depth: 1,
                SessionId: scope.SessionId, MaxReferenceDepth: AiTurnCallContext.DefaultMaxReferenceDepth,
                Preview: false, AutoRun: null)
            : null;
        var subInvoker = subContext is null ? null : subAgentInvoker;

        var requestA = new AiTurnToolsetRequest(
            currentUser.IsAdmin,
            AiTurnToolsetBuilder.RoleIds(currentUser),
            Skills: null,
            ExcludeWriteTools: false,
            SkillRefs: null,
            SubAgents: subAgents,
            SubContext: subContext,
            SubAgentInvoker: subInvoker,
            TurnScope: scope,
            AgentId: call.AgentId,
            AgentVersionId: call.AgentVersionId);
        var entriesA = await toolCatalog.ResolveEntriesAsync(requestA, applyBudget: false, ct).ConfigureAwait(false);

        var selected = new List<AiToolCatalog.AiToolEntry>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entriesA)
        {
            var key = entry.Descriptor.ToolKey;
            if (AiToolKeys.IsMcpToolKey(key) || AiToolKeys.IsSkillToolKey(key) || !seenKeys.Add(key))
            {
                continue;
            }

            if (!AiToolKeys.IsSubAgentToolKey(key))
            {
                var allowedByMode = isAll || toolNameSet.Contains(entry.Function.Name);
                if (!allowedByMode || (!spec.AllowWriteTools && entry.Descriptor.WritesData))
                {
                    continue;
                }
            }

            selected.Add(entry);
        }

        var mcpIds = (spec.McpServerIds ?? []).Where(static id => id > 0).Distinct().ToArray();
        if (mcpIds.Length > 0)
        {
            var requestB = new AiTurnToolsetRequest(
                currentUser.IsAdmin,
                AiTurnToolsetBuilder.RoleIds(currentUser),
                Skills: new AiAgentSkillsConfig(ToolNames: [],
                    McpServerIds: mcpIds.Select(static id => id.ToString(CultureInfo.InvariantCulture)).ToArray()),
                ExcludeWriteTools: false,
                SkillRefs: null,
                SubAgents: [],
                SubContext: null,
                SubAgentInvoker: null,
                TurnScope: scope,
                AgentId: call.AgentId,
                AgentVersionId: call.AgentVersionId);
            var entriesB = await toolCatalog.ResolveEntriesAsync(requestB, applyBudget: false, ct)
                .ConfigureAwait(false);
            foreach (var entry in entriesB)
            {
                if (AiToolKeys.IsMcpToolKey(entry.Descriptor.ToolKey) && seenKeys.Add(entry.Descriptor.ToolKey))
                {
                    selected.Add(entry);
                }
            }
        }

        var budgeted = toolCatalog.ApplyToolBudget(selected);
        var subNames = subAgents.ToDictionary(static sub => sub.AgentId, static sub => sub.Name);
        return BuildCore(scope, budgeted, subContext, subNames, autoRun);
    }

    /// <summary>单工具直调：按运行期函数名精确匹配授权可见条目，不受 Agent 白名单与 MCP 声明约束。</summary>
    public async Task<AiNodeToolsetBuild> BuildForSingleToolAsync(AiNodeCallContext call,
        string toolName, AiAutoRunBudget? autoRun, CancellationToken ct)
    {
        var scope = CreateScope(call);
        var request = new AiTurnToolsetRequest(
            currentUser.IsAdmin,
            AiTurnToolsetBuilder.RoleIds(currentUser),
            Skills: null,
            ExcludeWriteTools: false,
            SkillRefs: null,
            SubAgents: [],
            SubContext: null,
            SubAgentInvoker: null,
            TurnScope: scope,
            AgentId: call.AgentId,
            AgentVersionId: call.AgentVersionId);
        var entries = await toolCatalog.ResolveEntriesAsync(request, applyBudget: false, ct).ConfigureAwait(false);
        var selected = entries
            .Where(entry => string.Equals(entry.Function.Name, toolName, StringComparison.Ordinal))
            .Take(1)
            .ToList();
        var budgeted = toolCatalog.ApplyToolBudget(selected);

        return BuildCore(scope, budgeted, null, new Dictionary<long, string>(), autoRun);
    }

    private async Task<List<AiPublishedAgent>> ResolveSubAgentsAsync(AiNodeCallContext call,
        IReadOnlyList<long>? requestedIds, CancellationToken ct)
    {
        var ids = (requestedIds ?? []).Where(static id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var domain = await clientDomain.GetDomainAsync(ct).ConfigureAwait(false);
        var published = await agentRuntimeReader.ListPublishedByIdsAsync(ids, domain, ct).ConfigureAwait(false);
        var byId = published
            .Where(sub => sub.AgentId != call.AgentId
                          && !string.Equals(sub.Config.OrchestrationMode, AiOrchestrationModes.Graph,
                              StringComparison.OrdinalIgnoreCase))
            .GroupBy(static sub => sub.AgentId)
            .ToDictionary(static group => group.Key, static group => group.First());

        var result = new List<AiPublishedAgent>(ids.Length);
        foreach (var id in ids)
        {
            if (byId.TryGetValue(id, out var sub))
            {
                result.Add(sub);
            }
        }

        return result;
    }

    private AiTurnToolScope CreateScope(AiNodeCallContext call)
    {
        var settings = options.CurrentValue;
        return new AiTurnToolScope
        {
            UserId = currentUser.UserId ?? 0,
            SessionId = call.SessionId ?? $"graph-{call.RunId}",
            Preview = false,
            Proposals = new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(settings.DocumentTools),
            SkillResourceBudget = new AiSkillResourceTurnBudget(settings.Skill),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(StringComparer.Ordinal),
            Retrieval = new AiRetrievalLedger(timeProvider)
        };
    }

    // 与整轮对话同一护栏编排点：超时 / 审批 / 结果削减 / 指标 / 技能归因全走中间件管道，
    // 工具预算实例必须与中间件作用域共享同一个计数器。
    private AiNodeToolsetBuild BuildCore(AiTurnToolScope scope,
        IReadOnlyList<AiToolCatalog.AiToolEntry> selected,
        AiSubAgentCallContext? subContext,
        IReadOnlyDictionary<long, string> subAgentNames,
        AiAutoRunBudget? autoRun)
    {
        var settings = options.CurrentValue;
        var budget = new AiToolTurnBudget(settings.Tools);
        var attemptScope = new AiTurnAttemptScope
        {
            ToolScope = scope,
            ToolBudget = budget,
            ToolTimeout = TimeSpan.FromSeconds(Math.Max(1, settings.Tools.TimeoutSeconds)),
            ToolHardCap = Math.Min(Math.Max(1, settings.Tools.HardResultCharsCap),
                Math.Max(1, settings.Tools.MaxTotalResultChars)),
            AutoRun = autoRun,
            DynamicSearch = null,
            SubContext = subContext,
            SubAgentNames = subAgentNames,
            Retrieval = scope.Retrieval
        };
        var invoker = middlewarePipeline.BuildToolInvoker(attemptScope);
        var tools = selected
            .Select(entry => (AITool)new AiMiddlewareAIFunction(entry.Descriptor, entry.Function, invoker))
            .ToList();

        return new AiNodeToolsetBuild(tools, scope, budget);
    }
}
