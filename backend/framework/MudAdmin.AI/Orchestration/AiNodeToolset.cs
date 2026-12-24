using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 节点工具集构建结果：护栏包装后的可见工具、轮级作用域（提案槽位/检索账本）与单轮工具预算。
/// </summary>
internal sealed record AiNodeToolsetBuild(
    IReadOnlyList<AITool> Tools,
    AiTurnToolScope Scope,
    AiToolTurnBudget Budget);

/// <summary>
/// 节点执行期工具装配：复用 <see cref="AiToolCatalog"/> 的授权/去重口径与统一护栏，
/// 不新建第二套预算或提案体系；工具名白名单为空表示按当前用户授权全量挂载。
/// </summary>
internal sealed class AiNodeToolsetBuilder(
    AiToolCatalog toolCatalog,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    MudAdmin.AI.Middleware.AiMiddlewarePipeline middlewarePipeline,
    TimeProvider timeProvider)
{
    /// <summary>按节点声明构建工具集与作用域。</summary>
    public async Task<AiNodeToolsetBuild> BuildAsync(AiNodeCallContext call,
        IReadOnlyList<AiNodeToolSpec>? specs, bool allowWriteTools, AiAutoRunBudget? autoRun,
        CancellationToken ct)
    {
        var settings = options.CurrentValue;
        var budget = new AiToolTurnBudget(settings.Tools);
        var scope = new AiTurnToolScope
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

        var request = new AiTurnToolsetRequest(
            currentUser.IsAdmin,
            AiTurnToolsetBuilder.RoleIds(currentUser),
            Skills: null,
            ExcludeWriteTools: !allowWriteTools,
            SkillRefs: null,
            SubAgents: [],
            SubContext: null,
            SubAgentInvoker: null,
            TurnScope: scope,
            AgentId: call.AgentId,
            AgentVersionId: call.AgentVersionId);
        var entries = await toolCatalog.ResolveEntriesAsync(request, applyBudget: true, ct).ConfigureAwait(false);
        var selected = specs is { Count: > 0 }
            ? entries.Where(entry => specs.Any(spec =>
                string.Equals(spec.Name, entry.Function.Name, StringComparison.Ordinal))).ToList()
            : entries;

        // 与整轮对话同一护栏编排点：超时 / 审批 / 结果削减 / 指标 / 技能归因全走中间件管道，
        // 不再保留第二套直接包装实现；节点轮级状态仍以作用域承载。
        var timeout = TimeSpan.FromSeconds(Math.Max(1, settings.Tools.TimeoutSeconds));
        var hardCap = Math.Min(Math.Max(1, settings.Tools.HardResultCharsCap),
            Math.Max(1, settings.Tools.MaxTotalResultChars));
        var attemptScope = new AiTurnAttemptScope
        {
            ToolScope = scope,
            ToolBudget = budget,
            ToolTimeout = timeout,
            ToolHardCap = hardCap,
            AutoRun = autoRun,
            DynamicSearch = null,
            SubContext = null,
            SubAgentNames = new Dictionary<long, string>(),
            Retrieval = scope.Retrieval
        };
        var invoker = middlewarePipeline.BuildToolInvoker(attemptScope);
        var tools = selected
            .Select(entry => (AITool)new MudAdmin.AI.Middleware.AiMiddlewareAIFunction(
                entry.Descriptor, entry.Function, invoker))
            .ToList();

        return new AiNodeToolsetBuild(tools, scope, budget);
    }
}
