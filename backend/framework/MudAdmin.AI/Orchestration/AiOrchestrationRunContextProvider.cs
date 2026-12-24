using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// graph 运行上下文装配（FR-B/S1-g）：在对话入口一次性完成请求校验、发布快照解析、
/// 附件引用映射、会话历史装配与节点端口构造，产出模块可直接执行的 <see cref="AiOrchestrationPreparedRun"/>。
/// <para>
/// 分流只读发布快照的 <c>OrchestrationMode</c> 字段，不做二次查询；非 graph 返回 null，
/// 由既有 <see cref="AiTurnEngine"/> 继续处理（config 模式链路零改动）。
/// </para>
/// <para>
/// 挂起续跑走 <see cref="PrepareResumeAsync"/>：用运行绑定重建同一口径的上下文，
/// DSL 三元组校验由模块执行，本端只负责装配、不解释检查点。
/// </para>
/// </summary>
internal sealed class AiOrchestrationRunContextProvider(
    AiTurnRequestGuard guard,
    AiAgentTurnResolver resolver,
    AiAttachmentTurnPreparer attachmentPreparer,
    AiHistoryAssembler historyAssembler,
    ICurrentUser currentUser,
    IAiNodeModelInvoker modelInvoker,
    IAiNodeAgentRunner agentRunner,
    IAiToolInvoker toolInvoker,
    IEnumerable<IKnowledgeRetriever> retrievers,
    IAiNodeQuotaPort quota,
    IAiNodeContentMaskPort mask,
    IAiCitationBinder? citationBinder = null) : IAiOrchestrationRunContextProvider
{
    /// <inheritdoc />
    public async Task<AiOrchestrationPreparedRun?> PrepareAsync(AiChatRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var input = await guard.ValidateAsync(request, ct).ConfigureAwait(false);
        var resolution = await resolver.ResolveAsync(input, ct).ConfigureAwait(false);
        if (!string.Equals(AiOrchestrationModes.Normalize(resolution.Agent.Config.OrchestrationMode),
                AiOrchestrationModes.Graph, StringComparison.Ordinal))
        {
            // config 模式：不接管，交回既有引擎（避免双份会话/用量/预扣）
            return null;
        }

        var workflow = resolution.Agent.Config.Workflow
            ?? throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                "该智能体为 graph 模式但发布快照未冻结工作流，请重新发布");

        var assembly = await historyAssembler.AssembleAsync(resolution.Agent, resolution.Model,
            resolution.Scope, resolution.Instructions, [], input, ct).ConfigureAwait(false);

        return new AiOrchestrationPreparedRun(
            resolution.Agent.AgentId,
            resolution.Agent.AgentVersionId,
            input.SessionId,
            workflow,
            resolution.Model.ModelKey,
            assembly.History,
            ToReferences(input.Attachments),
            resolution.Agent.Config.Knowledge,
            BuildPorts(workflow),
            input.UserContent,
            currentUser.UserId ?? 0,
            currentUser.LoginUser?.Username,
            AiWorkflowRunSources.Chat);
    }

    /// <inheritdoc />
    public async Task<AiOrchestrationPreparedRun> PrepareResumeAsync(AiOrchestrationRunBinding binding,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(binding);

        var input = new AiTurnPreparedInput(
            binding.Query,
            binding.Attachments?.Select(static reference => new AiChatAttachment(reference.Kind, reference.OssId))
                .ToArray() ?? [],
            string.Empty,
            Preview: false,
            SessionId: string.IsNullOrWhiteSpace(binding.SessionId)
                ? Guid.NewGuid().ToString("N")
                : binding.SessionId,
            AgentId: binding.AgentId,
            KnowledgeBaseId: null,
            ModelKey: null,
            Override: null,
            PreviewAgentVersionId: null);

        var resolution = await resolver.ResolveAsync(input, ct).ConfigureAwait(false);
        if (!string.Equals(AiOrchestrationModes.Normalize(resolution.Agent.Config.OrchestrationMode),
                AiOrchestrationModes.Graph, StringComparison.Ordinal))
        {
            throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                "该智能体已切换为 config 模式，无法从 graph 检查点续跑");
        }

        var workflow = resolution.Agent.Config.Workflow
            ?? throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                "该智能体已重新发布且不再包含 graph 工作流，无法续跑");

        // 续跑只重跑被挂起节点：历史仍按同一口径装配，避免下游节点丢失会话语境
        var assembly = await historyAssembler.AssembleAsync(resolution.Agent, resolution.Model,
            resolution.Scope, resolution.Instructions, [], input, ct).ConfigureAwait(false);

        return new AiOrchestrationPreparedRun(
            resolution.Agent.AgentId,
            resolution.Agent.AgentVersionId,
            input.SessionId,
            workflow,
            resolution.Model.ModelKey,
            assembly.History,
            binding.Attachments,
            resolution.Agent.Config.Knowledge,
            BuildPorts(workflow),
            binding.Query,
            binding.UserId,
            binding.UserName,
            binding.Source);
    }

    /// <summary>构造节点端口集合（与评测执行共用 <see cref="AiNodePortsFactory"/> 同一口径）。</summary>
    private AiNodePorts BuildPorts(AiWorkflowDsl workflow)
        => AiNodePortsFactory.Build(workflow, modelInvoker, agentRunner, toolInvoker, retrievers, quota, mask,
            citationBinder);

    private static IReadOnlyList<AiNodeAttachmentRef>? ToReferences(IReadOnlyList<AiChatAttachment> attachments)
        => attachments.Count == 0
            ? null
            : attachments.Select(static attachment => new AiNodeAttachmentRef(attachment.Kind, attachment.OssId))
                .ToArray();
}
