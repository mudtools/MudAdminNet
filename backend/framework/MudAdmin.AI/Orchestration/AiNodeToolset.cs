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
        var entries = await toolCatalog.BuildTurnEntriesAsync(request, ct).ConfigureAwait(false);
        var selected = specs is { Count: > 0 }
            ? entries.Where(entry => specs.Any(spec =>
                string.Equals(spec.Name, entry.Function.Name, StringComparison.Ordinal))).ToList()
            : entries;

        // 与整轮对话同一护栏：超时 / 错误信封 / 结果硬上限 / 单轮预算
        var timeout = TimeSpan.FromSeconds(Math.Max(1, settings.Tools.TimeoutSeconds));
        var hardCap = Math.Min(Math.Max(1, settings.Tools.HardResultCharsCap),
            Math.Max(1, settings.Tools.MaxTotalResultChars));
        var tools = selected
            .Select(entry => (AITool)new GuardedAIFunction(entry.Function, timeout, hardCap, budget,
                autoRun: autoRun, toolKey: entry.ToolKey))
            .ToList();

        return new AiNodeToolsetBuild(tools, scope, budget);
    }
}
