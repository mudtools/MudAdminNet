using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Runtime;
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
    AiMiddlewarePipeline middlewarePipeline,
    AiPushTurnRuntime pushRuntime,
    IAiTokenCounter tokenCounter) : IAiTurnPlanner
{
    /// <summary>准备一次请求并产出首个模型尝试计划。</summary>
    public async Task<(AiTurnPreparation Preparation, AiTurnAttemptPlan Plan)> PrepareAsync(AiChatRequest request,
        AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker, CancellationToken ct)
    {
        var input = await guard.ValidateAsync(request, ct);
        var resolution = await resolver.ResolveAsync(input, ct);

        // Push 运行态门控：仅长任务（自动运行 / 指定智能体）启用；交互短问答与预览、子轮不登记，
        // 保证「默认否」——未命中时不产生任何运行行，也不进纠偏/停止入口。
        // 句柄随准备结果冻结传递给引擎：不依赖异步流上下文回传（AsyncLocal 跨 await 边界不向上传播）。
        AiPushTurnHandle? pushHandle = null;
        IAiTurnRunHandle? runHandle = null;
        if (!call.IsSubAgentThread && !input.Preview)
        {
            // 交互短流：控制器已登记并把句柄绑定到异步流；规划只读取，不新增构造依赖。
            runHandle = AiChatRunFlow.Current;
            // 请求携带的 runId 只作为一致性校验：与异步流上绑定的句柄不一致时以流为准（不信任客户端回传值）
            if (runHandle is not null && request.ChatRunId is not null && runHandle.RunId != request.ChatRunId)
            {
                runHandle = null;
            }
            else if (runHandle is null && pushRuntime.IsEnabled
                && (input.AutoRun is not null || input.AgentId > 0))
            {
                pushHandle = await pushRuntime.AttachNewAsync(input.SessionId, ct).ConfigureAwait(false);
            }
        }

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
            AgenticDepth: resolution.AgenticDepth)
        {
            Push = pushHandle,
            Run = runHandle
        };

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
        // Push 句柄挂到本次尝试作用域：降级重投也沿用同一准备结果（同一运行行）
        if (preparation.Push is not null)
        {
            toolset.Scope.Push = preparation.Push;
        }

        // 交互运行句柄同样随尝试作用域下发，供护栏步前与协调器边界读取
        if (preparation.Run is not null)
        {
            toolset.Scope.Run = preparation.Run;
        }

        var history = await historyAssembler.AssembleAsync(preparation.Agent, resolution.Model,
            resolution.Scope, resolution.Instructions, preparation.KnowledgeContext, input, ct);

        // 启动前装配：中间件按请求改写指令/工具集/直返表，摘要由会话中间件从冻结草稿填充；
        // 草稿只作用于本次尝试，后续降级重投重新装配（轮级作用域同样每次新建）。
        var draft = new AiTurnAgentDraft(toolset.Scope, resolution.Model, preparation)
        {
            Instructions = resolution.Instructions,
            Tools = [.. toolset.Tools],
            History = history,
            // 直返表先落贡献者声明，BeforeAgent 可继续改写/覆盖（同一张表，不双写）
            DirectReturn = toolset.DirectReturn.Count > 0
                ? new Dictionary<string, string>(toolset.DirectReturn, StringComparer.Ordinal)
                : null
        };
        draft = await middlewarePipeline.BeforeAgentAsync(toolset.Scope, draft, ct);
        var instructions = draft.Instructions ?? resolution.Instructions;
        var tools = draft.Tools;

        var messages = AiTurnMessageComposer.BuildTurnMessages(history.History, preparation.KnowledgeContext,
            preparation.MemoryContext, preparation.UserContent, preparation.Attachments, draft.Summary);
        messages = await ApplyBeforeModelRewriteAsync(toolset.Scope, messages, ct);
        var directReply = draft.DirectReturn is not null
            && draft.DirectReturn.TryGetValue(preparation.UserContent, out var reply)
            ? reply
            : null;

        var contextBreakdownJson = AiContextBreakdownCalculator.BuildJson(tokenCounter,
            instructions, messages, preparation.KnowledgeContext.Count,
            preparation.MemoryContext.Count, tools, toolset.ToolKeys);
        return new AiTurnAttemptPlan(preparation, call, resolution.Model, instructions,
            preparation.ChatMode, resolution.EffectiveParameters, tools, messages,
            history.ContextReset, resolution.Scope, toolset.Scope, DirectReply: directReply,
            ContextBreakdownJson: contextBreakdownJson);
    }

    /// <summary>
    /// 模型输入重写：只改写本轮用户消息的纯文本，保留角色与多模态内容；
    /// 带附件的用户消息内容含附件文本，重写会破坏定位语义，故整条跳过（保持原样）。
    /// </summary>
    private async Task<List<ChatMessage>> ApplyBeforeModelRewriteAsync(AiTurnAttemptScope scope,
        List<ChatMessage> messages, CancellationToken ct)
    {
        if (messages.Count == 0)
        {
            return messages;
        }

        var last = messages[^1];
        if (last.Role != ChatRole.User || last.Contents.Count != 1 || last.Contents[0] is not TextContent)
        {
            return messages;
        }

        var text = last.Text;
        if (string.IsNullOrEmpty(text))
        {
            return messages;
        }

        var rewritten = await middlewarePipeline.BeforeModelRewriteAsync(scope, text, ct).ConfigureAwait(false);
        if (string.Equals(rewritten, text, StringComparison.Ordinal) || string.IsNullOrEmpty(rewritten))
        {
            return messages;
        }

        messages[^1] = new ChatMessage(ChatRole.User, rewritten);
        return messages;
    }
}
