using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Tools;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>工具集构建结果：可见工具、一一对应的 ToolKey、直返表与本次尝试的轮级作用域。</summary>
internal sealed record AiToolsetBuild(IReadOnlyList<AITool> Tools, AiTurnAttemptScope Scope,
    IReadOnlyList<string> ToolKeys, IReadOnlyDictionary<string, string> DirectReturn);

/// <summary>
/// 工具集构建阶段：解析可用子智能体、调用工具目录按「模型能力 ∩ 发布快照 ∩ 当前用户授权」裁剪、
/// 合并中间件贡献（含动态工具检索），用中间件管道包装（超时/审批/限流/结果削减/指标），
/// 并创建本次尝试的轮级工具作用域。
/// </summary>
internal sealed partial class AiTurnToolsetBuilder(
    AiToolCatalog toolCatalog,
    IAiAgentRuntimeReader agentRuntimeReader,
    ICurrentClientDomain clientDomain,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    AiAutoRunBudget autoRunBudget,
    IAiSkillEventRecorder skillEventRecorder,
    AiMiddlewarePipeline middlewarePipeline,
    TimeProvider timeProvider,
    IEnumerable<IKnowledgeRetriever> knowledgeRetrievers,
    IEnumerable<IAiKnowledgeClaimReader> claimReaders)
{
    /// <summary>构建本次尝试的工具集与轮级作用域。</summary>
    public async Task<AiToolsetBuild> BuildAsync(AiTurnPreparation preparation,
        AiAgentTurnResolution resolution, AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker,
        CancellationToken ct)
    {
        var model = resolution.Model;
        var settings = options.CurrentValue;
        var isAgentic = string.Equals(resolution.RetrievalMode, AiRetrievalModes.Agentic, StringComparison.OrdinalIgnoreCase);
        var agenticBudget = isAgentic
            ? AiAgenticBudget.Create(resolution.AgenticDepth, settings, NullLogger.Instance)
            : null;
        // 降级重投会重新进入本方法，从而拿到全新预算；轮级作用域必须先于工具构建创建，
        // 供提案/文档读取类来源在闭包中捕获并显式传参。Agentic 工具次数上限取五维预算而非普通工具上限。
        var toolBudget = agenticBudget is not null
            ? new AiToolTurnBudget(settings.Tools, agenticBudget.MaxToolCalls)
            : new AiToolTurnBudget(settings.Tools);
        var maxModelSteps = agenticBudget?.MaxModelSteps ?? Math.Max(1, settings.Model.Steps.MaxStepsPerTurn);
        var documentBudget = new AiDocumentTurnBudget(settings.DocumentTools);
        var skillBudget = new AiSkillResourceTurnBudget(settings.Skill);
        var timeout = TimeSpan.FromSeconds(Math.Max(1, settings.Tools.TimeoutSeconds));
        var hardCap = Math.Min(Math.Max(1, settings.Tools.HardResultCharsCap),
            Math.Max(1, settings.Tools.MaxTotalResultChars));
        // Agentic 检索账本：每次尝试新建，工具命中与终帧引用绑定共享同一实例；
        // 注入 TimeProvider 与停滞阈值以支持预算判定（可测、不使用本地时钟）
        var retrievalLedger = new AiRetrievalLedger(timeProvider, settings.Rag.Agentic.StallThreshold);
        var probeRetriever = knowledgeRetrievers.FirstOrDefault();
        var probeClaimReader = claimReaders.FirstOrDefault();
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

        // 动态检索挂载清单跨尝试共享：首轮 search_tools 命中后写入，降级重投仍可复用
        var mountedDynamicTools = preparation.DynamicMountedTools ?? [];
        if (preparation.DynamicMountedTools is null)
        {
            preparation = preparation with { DynamicMountedTools = mountedDynamicTools };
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

            // 授权后的完整候选（未做工具数预算）：动态检索只能在此集合内挂载，不绕过授权
            var candidateEntries = await toolCatalog.ResolveEntriesAsync(request, applyBudget: false, ct);
            var candidates = candidateEntries
                .Select(entry => new AiDynamicToolCandidate(entry.Descriptor, entry.Function))
                .ToList();
            var dynamicSearch = new AiDynamicToolSearchState(
                settings.Tools.DynamicSearchThreshold, candidates, mountedDynamicTools);

            var attemptScope = new AiTurnAttemptScope
            {
                ToolScope = toolScope,
                ToolBudget = toolBudget,
                ToolTimeout = timeout,
                ToolHardCap = hardCap,
                AutoRun = preparation.AutoRun is null ? null : autoRunBudget,
                DynamicSearch = dynamicSearch,
                SubContext = subContext,
                SubAgentNames = subAgents.ToDictionary(item => item.AgentId, item => item.Name),
                Retrieval = retrievalLedger,
                MaxModelSteps = maxModelSteps,
                ForcedFirstRetrieval = isAgentic && settings.Rag.Agentic.ForcedFirstRetrieval,
                MaxParallelReadOnly = settings.Tools.MaxParallelReadOnly,
                Synthesis = settings.Model.Synthesis,
                AgenticBudget = agenticBudget,
                ProbeRetriever = probeRetriever,
                ProbeClaimReader = probeClaimReader,
                AgenticOptions = settings.Rag.Agentic
            };

            // 候选数未超过动态检索阈值时全量挂载：此时 search_tools 未启用，先裁剪会让被裁工具永久丢失；
            // 超过阈值才应用工具数预算，被裁工具可经 search_tools 命中后按已挂载键找回。
            var useToolBudget = ShouldApplyToolBudget(candidates.Count, settings.Tools.DynamicSearchThreshold);
            var selected = (await toolCatalog.ResolveEntriesAsync(request, applyBudget: useToolBudget, ct)).ToList();
            // 动态挂载并入：仅从授权候选中按已挂载键补齐，去重且不超出工具数预算的语义不变
            var selectedKeys = new HashSet<string>(selected.Select(entry => entry.Descriptor.ToolKey),
                StringComparer.Ordinal);
            foreach (var candidate in candidates)
            {
                if (mountedDynamicTools.Contains(candidate.Descriptor.ToolKey)
                    && selectedKeys.Add(candidate.Descriptor.ToolKey))
                {
                    selected.Add(new AiToolCatalog.AiToolEntry(candidate.Descriptor, candidate.Function));
                }
            }

            // 中间件贡献（search_tools 等）自动合并，免手工 Bind
            var contributed = await middlewarePipeline.ContributeToolsAsync(request, attemptScope, ct);
            foreach (var item in contributed)
            {
                if (selectedKeys.Add(item.Descriptor.ToolKey))
                {
                    selected.Add(new AiToolCatalog.AiToolEntry(item.Descriptor, item.Function));
                }
            }

            // 直返表：贡献者按请求声明精确匹配的直返回复，随工具集结果交给启动前装配
            var directReturn = middlewarePipeline.CollectReturnDirectlyTables(request);

            // 统一走中间件洋葱：超时 / 错误信封 / 结果硬上限 / 预算 / 指标
            var invoker = middlewarePipeline.BuildToolInvoker(attemptScope);
            foreach (var entry in selected)
            {
                tools.Add(new AiMiddlewareAIFunction(entry.Descriptor, entry.Function, invoker));
                toolKeys.Add(entry.Descriptor.ToolKey);
            }

            return new AiToolsetBuild(tools, attemptScope, toolKeys, directReturn);
        }

        return new AiToolsetBuild(tools, new AiTurnAttemptScope
        {
            ToolScope = toolScope,
            ToolBudget = toolBudget,
            ToolTimeout = timeout,
            ToolHardCap = hardCap,
            AutoRun = preparation.AutoRun is null ? null : autoRunBudget,
            SubContext = subContext,
            SubAgentNames = subAgents.ToDictionary(item => item.AgentId, item => item.Name),
            Retrieval = retrievalLedger,
            MaxModelSteps = maxModelSteps,
            ForcedFirstRetrieval = isAgentic && settings.Rag.Agentic.ForcedFirstRetrieval,
            MaxParallelReadOnly = settings.Tools.MaxParallelReadOnly,
            Synthesis = settings.Model.Synthesis,
            AgenticBudget = agenticBudget,
            ProbeRetriever = probeRetriever,
            ProbeClaimReader = probeClaimReader,
            AgenticOptions = settings.Rag.Agentic
        }, toolKeys, new Dictionary<string, string>(StringComparer.Ordinal));
    }

    /// <summary>
    /// 是否启用工具数预算：候选数超过动态检索阈值才裁剪，否则必须全量挂载——
    /// 未超阈值时 search_tools 不贡献，任何裁剪都会让被裁工具在本轮无从找回。
    /// </summary>
    internal static bool ShouldApplyToolBudget(int candidateCount, int threshold)
        => candidateCount > Math.Max(0, threshold);

    /// <summary>当前用户角色 ID（工具授权按角色命中；未登录返回空集合）</summary>
    internal static long[] RoleIds(ICurrentUser currentUser)
        => currentUser.LoginUser?.Roles.Select(role => role.RoleId).Distinct().ToArray() ?? [];
}
