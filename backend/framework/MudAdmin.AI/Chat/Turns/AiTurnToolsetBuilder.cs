using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Tools;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>工具集构建结果：可见工具、一一对应的 ToolKey 与本次尝试的轮级作用域。</summary>
internal sealed record AiToolsetBuild(IReadOnlyList<AITool> Tools, AiTurnAttemptScope Scope,
    IReadOnlyList<string> ToolKeys);

/// <summary>
/// 工具集构建阶段：解析可用子智能体、调用工具目录按「模型能力 ∩ 发布快照 ∩ 当前用户授权」裁剪、
/// 用统一护栏包装（超时 / 错误信封 / 结果硬上限 / 单轮预算），并创建本次尝试的轮级工具作用域。
/// </summary>
internal sealed partial class AiTurnToolsetBuilder(
    AiToolCatalog toolCatalog,
    IAiAgentRuntimeReader agentRuntimeReader,
    ICurrentClientDomain clientDomain,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    AiAutoRunBudget autoRunBudget,
    IAiSkillEventRecorder skillEventRecorder,
    TimeProvider timeProvider)
{
    /// <summary>构建本次尝试的工具集与轮级作用域。</summary>
    public async Task<AiToolsetBuild> BuildAsync(AiTurnPreparation preparation,
        AiAgentTurnResolution resolution, AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker,
        CancellationToken ct)
    {
        var model = resolution.Model;
        var settings = options.CurrentValue;
        // 降级重投会重新进入本方法，从而拿到全新预算（F4）；轮级作用域必须先于工具构建创建，
        // 供提案/文档读取类来源在闭包中捕获并显式传参
        var toolBudget = new AiToolTurnBudget(settings.Tools);
        var documentBudget = new AiDocumentTurnBudget(settings.DocumentTools);
        var skillBudget = new AiSkillResourceTurnBudget(settings.Skill);
        // Agentic 检索账本：每次尝试新建，工具命中与终帧引用绑定共享同一实例；
        // 注入 TimeProvider 以支持三维预算中的墙钟判定（可测、不使用 DateTime.Now）
        var retrievalLedger = new AiRetrievalLedger(timeProvider);
        var tools = new List<AITool>();
        var toolKeys = new List<string>();

        var userId = currentUser.UserId ?? 0;
        // 引导归因器跨本轮多次尝试共享（降级重投不重复计数），由技能来源在装配时登记依赖工具；
        // 预览轮的事件一律不带会话标识，避免合成会话计入指标
        var guidance = preparation.SkillGuidance
            ?? new AiSkillGuidanceTracker(skillEventRecorder,
                preparation.Preview ? null : preparation.SessionId, userId);
        if (preparation.SkillGuidance is null)
        {
            preparation = preparation with { SkillGuidance = guidance };
        }

        var toolScope = new AiTurnToolScope
        {
            UserId = userId,
            SessionId = preparation.SessionId,
            Preview = preparation.Preview,
            Proposals = new AiToolProposalState(),
            DocumentBudget = documentBudget,
            SkillResourceBudget = skillBudget,
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(StringComparer.Ordinal),
            SkillGuidance = guidance,
            Retrieval = retrievalLedger
        };
        // 每次尝试都是全新提案槽位：旧尝试的待确认动作不得漏到本次或运行票据上
        if (preparation.AutoRun is { } autoRun)
        {
            autoRun.PendingAction = null;
        }

        IReadOnlyList<AiPublishedAgent> subAgents = [];
        AiSubAgentCallContext? subContext = null;
        if (model.SupportsTools)
        {
            // 子智能体工具：只挂载发布快照声明且当前端可见者；
            // 嵌套调用上下文由本轮归因推导，深度 +1、父行 id 指向本轮用量行。
            if (subAgentInvoker is not null && preparation.Agent.SubAgentIds is { Count: > 0 })
            {
                var domain = await clientDomain.GetDomainAsync(ct);
                subAgents = (await agentRuntimeReader.ListPublishedByIdsAsync(preparation.Agent.SubAgentIds,
                    domain, ct)).Where(sub => preparation.Agent.SubAgentIds.Contains(sub.AgentId)).ToArray();
                subContext = new AiSubAgentCallContext(call.TurnId, call.Depth + 1,
                    preparation.SessionId, call.MaxReferenceDepth, Preview: preparation.Preview,
                    AutoRun: preparation.AutoRun);
            }

            var request = new AiTurnToolsetRequest(currentUser.IsAdmin, RoleIds(currentUser),
                preparation.Agent.RuntimeSkills,
                ExcludeWriteTools: string.Equals(preparation.ChatMode, AiChatModes.Ask, StringComparison.Ordinal),
                preparation.Agent.SkillRefs, subAgents, subContext, subAgentInvoker, toolScope,
                AutoExecutableWriteTools: preparation.AutoRun?.AutoExecutableWriteTools,
                Knowledge: preparation.Scope.Config,
                KnowledgeIds: preparation.Scope.KnowledgeIds,
                RetrievalMode: resolution.RetrievalMode,
                AgenticDepth: resolution.AgenticDepth,
                AgentId: preparation.Agent.AgentId,
                AgentVersionId: preparation.Agent.AgentVersionId);
            var visibleTools = await toolCatalog.BuildTurnEntriesAsync(request, ct);
            // 统一护栏：超时 / 错误信封 / 结果硬上限 / 指标
            var timeout = TimeSpan.FromSeconds(Math.Max(1, settings.Tools.TimeoutSeconds));
            var hardCap = Math.Min(Math.Max(1, settings.Tools.HardResultCharsCap),
                Math.Max(1, settings.Tools.MaxTotalResultChars));
            foreach (var entry in visibleTools)
            {
                tools.Add(new GuardedAIFunction(entry.Function, timeout, hardCap, toolBudget,
                    autoRun: preparation.AutoRun is null ? null : autoRunBudget,
                    toolKey: entry.ToolKey, skillGuidance: guidance));
                toolKeys.Add(entry.ToolKey);
            }
        }

        return new AiToolsetBuild(tools, new AiTurnAttemptScope
        {
            ToolScope = toolScope,
            ToolBudget = toolBudget,
            SubContext = subContext,
            SubAgentNames = subAgents.ToDictionary(item => item.AgentId, item => item.Name),
            Retrieval = retrievalLedger
        }, toolKeys);
    }

    /// <summary>当前用户角色 ID（工具授权按角色命中；未登录返回空集合）</summary>
    internal static long[] RoleIds(ICurrentUser currentUser)
        => currentUser.LoginUser?.Roles.Select(role => role.RoleId).Distinct().ToArray() ?? [];
}
