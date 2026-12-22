using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 智能体与模型解析阶段：草稿/已发布/兜底智能体解析、受众过滤、作用域解析、模型解析与治理锁定、
/// 快照参数与本轮临时覆盖合成、指令兜底链与模式协议段、会话工作模式归一。
/// </summary>
internal sealed partial class AiAgentTurnResolver(
    IAiAgentRuntimeReader agentRuntimeReader,
    IAiModelRegistry modelRegistry,
    ICurrentClientDomain clientDomain,
    IEnumerable<IKnowledgeScopeResolver> knowledgeScopeResolvers,
    IEnumerable<IAiPromptSlotProvider> promptSlotProviders,
    IOptionsMonitor<AiOptions> options)
{
    /// <summary>解析本轮智能体、作用域、生效模型与指令。</summary>
    public async Task<AiAgentTurnResolution> ResolveAsync(AiTurnPreparedInput input, CancellationToken ct)
    {
        var publishedAgent = await ResolveAgentAsync(input, ct);
        var scope = await ResolveScopeAsync(input, publishedAgent, ct);

        var model = await ResolveModelAsync(input, publishedAgent, ct);
        // 快照参数覆盖模型资产默认值；本轮临时覆盖只改采样参数，校验范围与发布口径同源。
        model = ApplySnapshotParameters(model, publishedAgent.Config);
        model = ApplySamplingOverride(model, publishedAgent.Config, input.Override);
        var effectiveParameters = new AiAgentModelParameters(model.Temperature, model.TopP,
            model.MaxOutputTokens, model.ReasoningEffort, model.ReasoningOutput);

        var chatMode = AiChatModes.Normalize(publishedAgent.Config.Basic?.ChatMode);
        var instructions = await BuildInstructionsAsync(publishedAgent, model, chatMode, ct);

        // 顶层请求的深度上限取发布快照编排值（子轮由调用上下文保持父链路的值）。
        var maxReferenceDepth = publishedAgent.Config.Orchestration?.MaxReferenceDepth
            ?? AiTurnCallContext.DefaultMaxReferenceDepth;
        var (retrievalMode, agenticDepth) = ResolveRetrieval(publishedAgent.Config.Knowledge);

        return new AiAgentTurnResolution(publishedAgent, scope, model, instructions, chatMode,
            effectiveParameters, maxReferenceDepth, retrievalMode, agenticDepth);
    }

    /// <summary>
    /// 解析有效检索模式与深度：快照归一后受部署总闸降级——<c>Ai:Rag:AgenticRetrievalEnabled=false</c>
    /// 时一律按 prefetch 执行（深度档位保留原值，仅 agentic 生效）。
    /// </summary>
    internal (string RetrievalMode, string AgenticDepth) ResolveRetrieval(AiAgentKnowledgeConfig? knowledge)
    {
        var mode = AiRetrievalModes.Normalize(knowledge?.RetrievalMode);
        var depth = AiAgenticDepths.Normalize(knowledge?.AgenticDepth);
        return options.CurrentValue.Rag.AgenticRetrievalEnabled
            ? (mode, depth)
            : (AiRetrievalModes.Prefetch, depth);
    }

    /// <summary>解析本轮智能体：草稿预览取草稿快照，其余走已发布口径。</summary>
    private async Task<AiPublishedAgent> ResolveAgentAsync(AiTurnPreparedInput input, CancellationToken ct)
    {
        if (input.PreviewAgentVersionId is > 0)
        {
            // 草稿可能尚未发布，不能走已发布口径；适用端恒管理端，停用资产也允许配置页调试
            var draft = await agentRuntimeReader.GetDraftAsync(input.PreviewAgentVersionId.Value, ct)
                ?? throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                    "智能体草稿不存在或已被覆盖，请保存后重试");
            return draft;
        }

        return await ResolvePublishedAgentAsync(input.AgentId, ct);
    }

    private async Task<AiPublishedAgent> ResolvePublishedAgentAsync(long agentId, CancellationToken ct)
    {
        // 受众过滤必须发生在执行侧：列表过滤只影响可见性，直传 agentId 不能绕过适用端限制。
        // 「不可见」与「不存在」同语义，避免探测未对外开放的智能体是否存在。
        var domain = await clientDomain.GetDomainAsync(ct);
        var agent = agentId is > 0
            ? await agentRuntimeReader.GetAsync(agentId, domain, ct)
            : await agentRuntimeReader.GetByKeyAsync(AiBuiltInAgent.SystemAssistantKey, domain, ct);
        if (agent is not null)
        {
            return agent;
        }

        // 深链指定智能体不可用：显式拒绝（文案指向智能体治理对象）
        if (agentId is > 0)
        {
            throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                "智能体不可用或尚未发布，请联系管理员检查发布状态与受众配置");
        }

        // 系统助手缺失（种子缺失/被删/未发布）：兜底编排——智能体是可选增强，不能阻塞对话
        return BuildFallbackAgent();
    }

    /// <summary>兜底编排快照（AgentId=0，无发布版本）：默认模型 + 全局提示词 + 零知识/工具预算。</summary>
    internal static AiPublishedAgent BuildFallbackAgent()
    {
        var snapshot = new AiAgentSnapshot(
            AiAgentModes.SingleAgent,
            string.Empty, // ResolveAsync(空) 回落注册表默认模型
            new AiAgentPromptSnapshot(AiBuiltInAgent.SystemAssistantPromptKey, 0, string.Empty),
            new AiAgentModelParameters(),
            new AiAgentKnowledgeConfig(RecallEnabled: false),
            new AiAgentSkillsConfig(),
            new AiAgentOrchestrationConfig(),
            new AiAgentBasicConfig());
        return new AiPublishedAgent(0, 0, "system-fallback", "系统助手", null, 0,
            string.Empty, snapshot, []);
    }

    /// <summary>
    /// 解析本轮检索作用域：知识库作用域由知识模块裁决；未注册解析器时按「知识库不可用」显式拒绝，不静默退回。
    /// </summary>
    private async Task<AiChatScope> ResolveScopeAsync(AiTurnPreparedInput input, AiPublishedAgent agent,
        CancellationToken ct)
    {
        if (input.KnowledgeBaseId is not > 0)
        {
            return new AiChatScope(AiChatScopeKinds.Agent, agent.AgentId, agent.KnowledgeIds,
                agent.Config.Knowledge);
        }

        var resolver = knowledgeScopeResolvers.FirstOrDefault();
        if (resolver is null)
        {
            throw new AiChatException(AiChatErrorCodes.ScopeUnavailable, "知识库不可用");
        }

        return await resolver.ResolveAsync(input.KnowledgeBaseId.Value, ct);
    }

    /// <summary>
    /// 解析模型并执行治理锁定：锁定模型的智能体拒绝用户指定的其他模型；
    /// 降级重投由调用方带模型重新进入，不受此约束——降级是管理员配置的治理行为。
    /// </summary>
    private async Task<AiModelDescriptor> ResolveModelAsync(AiTurnPreparedInput input, AiPublishedAgent agent,
        CancellationToken ct)
    {
        var resolved = await modelRegistry.ResolveAsync(
            string.IsNullOrWhiteSpace(input.ModelKey) ? agent.Config.ModelKey : input.ModelKey, ct);
        if (agent.Config.Governance is { AllowModelOverride: false }
            && !string.IsNullOrWhiteSpace(input.ModelKey)
            && !string.Equals(agent.Config.ModelKey, resolved.ModelKey, StringComparison.Ordinal))
        {
            throw new AiChatException(AiChatErrorCodes.ModelLocked,
                "该智能体已锁定模型，如需更换请联系管理员");
        }

        return resolved;
    }

    /// <summary>装配指令：快照冻结提示词 → 模型级 → 全局；非 default 模式追加平台槽位协议段。</summary>
    internal async Task<string?> BuildInstructionsAsync(AiPublishedAgent agent, AiModelDescriptor model,
        string chatMode, CancellationToken ct)
    {
        var instructions = FirstNonEmpty(agent.Config.Prompt.Content, model.SystemPrompt,
            options.CurrentValue.SystemPrompt);
        if (string.Equals(chatMode, AiChatModes.Default, StringComparison.Ordinal))
        {
            return instructions;
        }

        var protocolSlot = string.Equals(chatMode, AiChatModes.Ask, StringComparison.Ordinal)
            ? AiPromptSlots.WorkAsk
            : AiPromptSlots.WorkPlan;
        var provider = promptSlotProviders.FirstOrDefault();
        var protocol = (provider is null ? null : await provider.ResolveAsync(protocolSlot, ct))
            ?? AiPromptSlots.BuiltIn(protocolSlot);
        if (!string.IsNullOrWhiteSpace(protocol))
        {
            instructions = string.IsNullOrWhiteSpace(instructions)
                ? protocol.Trim()
                : instructions.Trim() + "\n\n" + protocol.Trim();
        }

        return instructions;
    }

    /// <summary>发布快照冻结的采样参数覆盖模型资产默认值；提示词由调用方单独解析。</summary>
    internal static AiModelDescriptor ApplySnapshotParameters(AiModelDescriptor model, AiAgentSnapshot snapshot)
        => model with
        {
            Temperature = snapshot.Parameters.Temperature ?? model.Temperature,
            TopP = snapshot.Parameters.TopP ?? model.TopP,
            MaxOutputTokens = snapshot.Parameters.MaxOutputTokens ?? model.MaxOutputTokens,
            ReasoningEffort = snapshot.Parameters.ReasoningEffort ?? model.ReasoningEffort,
            ReasoningOutput = snapshot.Parameters.ReasoningOutput ?? model.ReasoningOutput
        };

    /// <summary>
    /// 本轮临时采样覆盖：与快照默认值合并后统一校验取值范围，null 字段保持快照值；
    /// 仅本轮生效、不落库、不受 <c>AllowModelOverride</c> 约束。
    /// </summary>
    internal static AiModelDescriptor ApplySamplingOverride(AiModelDescriptor model, AiAgentSnapshot snapshot,
        AiSamplingOverride? overview)
    {
        if (overview is null)
        {
            return model;
        }

        // 先合成再校验：保证「覆盖 + 快照」整体仍合法（快照值非法时本轮覆盖一并拒绝）
        AiAgentConfigCodec.NormalizeParameters(new AiAgentModelParameters(
            overview.Temperature ?? snapshot.Parameters.Temperature,
            overview.TopP ?? snapshot.Parameters.TopP,
            overview.MaxOutputTokens ?? snapshot.Parameters.MaxOutputTokens,
            overview.ReasoningEffort ?? snapshot.Parameters.ReasoningEffort));

        return model with
        {
            Temperature = overview.Temperature ?? model.Temperature,
            TopP = overview.TopP ?? model.TopP,
            MaxOutputTokens = overview.MaxOutputTokens ?? model.MaxOutputTokens,
            ReasoningEffort = overview.ReasoningEffort ?? model.ReasoningEffort
        };
    }

    /// <summary>取第一个非空白值（提示词兜底：快照 → 模型级 → 全局）</summary>
    internal static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
}
