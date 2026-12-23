using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Usage;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 对话准备与尝试规划：编排请求校验 → 智能体/模型解析 → 附件 →（知识 ∥ 记忆）→ 逐尝试
/// （工具集 → 历史 → 消息拼装）。准备结果一次冻结，降级重投只重建尝试计划。
/// </summary>
internal sealed partial class AiTurnPlanner(
    AiTurnRequestGuard guard,
    AiAgentTurnResolver resolver,
    AiAttachmentTurnPreparer attachmentPreparer,
    AiKnowledgeAugmenter knowledgeAugmenter,
    AiMemoryAugmenter memoryAugmenter,
    AiHistoryAssembler historyAssembler,
    AiTurnToolsetBuilder toolsetBuilder,
    IAiTokenCounter tokenCounter) : IAiTurnPlanner
{
    /// <summary>准备一次请求并产出首个模型尝试计划。</summary>
    public async Task<(AiTurnPreparation Preparation, AiTurnAttemptPlan Plan)> PrepareAsync(AiChatRequest request,
        AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker, CancellationToken ct)
    {
        var input = await guard.ValidateAsync(request, ct);
        var resolution = await resolver.ResolveAsync(input, ct);

        // 顶层请求的深度上限取发布快照编排值；子轮保持父链路传入的上限。
        if (!call.IsSubAgentThread)
        {
            call = call with { MaxReferenceDepth = resolution.MaxReferenceDepth };
        }

        var attachments = await attachmentPreparer.PrepareAsync(input, resolution.Model, ct);

        // 记忆召回恒执行；知识增强只在 prefetch 下进入准备阶段（Agentic 由模型在工具循环内自主检索，
        // 准备阶段不产生知识 system 消息，无命中严格模式判定下沉到终帧）
        var memoryTask = memoryAugmenter.AugmentAsync(resolution.Agent, input, ct);
        AiKnowledgeAugmentation knowledge;
        if (string.Equals(resolution.RetrievalMode, AiRetrievalModes.Agentic, StringComparison.Ordinal))
        {
            knowledge = new AiKnowledgeAugmentation([], [], null);
        }
        else
        {
            knowledge = await knowledgeAugmenter.AugmentAsync(resolution.Agent, resolution.Scope, input,
                resolution.Model, ct);
        }
        var memory = await memoryTask;

        var preparation = new AiTurnPreparation(input.SessionId, input.Preview, input.UserContent,
            input.AttachmentsJson, attachments, resolution.Agent, resolution.Scope, resolution.ChatMode,
            knowledge.Context, memory, knowledge.Citations, knowledge.NoHitReply,
            input.Override, AutoRun: input.AutoRun, RetrievalMode: resolution.RetrievalMode,
            AgenticDepth: resolution.AgenticDepth);

        var plan = await BuildAttemptPlanAsync(preparation, input, resolution, call, subAgentInvoker, ct);
        return (preparation, plan);
    }

    /// <summary>
    /// 降级重投：保留首次准备的智能体/作用域/知识/记忆/引用/无命中结论，
    /// 仅按新模型重算参数、指令与本次尝试的计划（含全新轮级工具作用域）。
    /// </summary>
    public async Task<AiTurnAttemptPlan> PrepareFallbackAsync(AiTurnPreparation preparation,
        AiModelDescriptor fallbackModel, AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker,
        CancellationToken ct)
    {
        var model = AiAgentTurnResolver.ApplySnapshotParameters(fallbackModel, preparation.Agent.Config);
        model = AiAgentTurnResolver.ApplySamplingOverride(model, preparation.Agent.Config,
            preparation.SamplingOverride);
        var effectiveParameters = new AiAgentModelParameters(model.Temperature, model.TopP,
            model.MaxOutputTokens, model.ReasoningEffort, model.ReasoningOutput);
        // 模型级提示词可能随降级模型变化，需要按新模型重算指令兜底链。
        var instructions = await resolver.BuildInstructionsAsync(preparation.Agent, model,
            preparation.ChatMode, ct);
        // 降级重投沿用同一准备阶段冻结的检索口径（模式/深度），不重新裁决总闸——
        // 否则部署开关在首轮与重投之间被改动时，同一轮对话会切换检索范式
        var degraded = new AiAgentTurnResolution(preparation.Agent, preparation.Scope, model, instructions,
            preparation.ChatMode, effectiveParameters, call.MaxReferenceDepth,
            preparation.RetrievalMode, preparation.AgenticDepth);

        return await BuildAttemptPlanAsync(preparation, new AiTurnPreparedInput(
                preparation.UserContent, [], preparation.AttachmentsJson ?? string.Empty, preparation.Preview,
                preparation.SessionId, preparation.Agent.AgentId, null, null,
                preparation.SamplingOverride, null, preparation.AutoRun),
            degraded, call, subAgentInvoker, ct);
    }

    private async Task<AiTurnAttemptPlan> BuildAttemptPlanAsync(AiTurnPreparation preparation,
        AiTurnPreparedInput input, AiAgentTurnResolution resolution, AiTurnCallContext call,
        IAiSubAgentInvoker? subAgentInvoker, CancellationToken ct)
    {
        var toolset = await toolsetBuilder.BuildAsync(preparation, resolution, call, subAgentInvoker, ct);
        var history = await historyAssembler.AssembleAsync(preparation.Agent, resolution.Model,
            resolution.Scope, resolution.Instructions, preparation.KnowledgeContext, input, ct);
        var messages = AiTurnMessageComposer.BuildTurnMessages(history.History, preparation.KnowledgeContext,
            preparation.MemoryContext, preparation.UserContent, preparation.Attachments, history.Summary);

        var contextBreakdownJson = AiContextBreakdownCalculator.BuildJson(tokenCounter,
            resolution.Instructions, messages, preparation.KnowledgeContext.Count,
            preparation.MemoryContext.Count, toolset.Tools, toolset.ToolKeys);
        return new AiTurnAttemptPlan(preparation, call, resolution.Model, resolution.Instructions,
            preparation.ChatMode, resolution.EffectiveParameters, toolset.Tools, messages,
            history.ContextReset, resolution.Scope, toolset.Scope, ContextBreakdownJson: contextBreakdownJson);
    }
}
