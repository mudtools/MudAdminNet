using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 节点端口装配唯一入口：对话分流（<see cref="AiOrchestrationRunContextProvider"/>）与评测执行适配器
/// 共用同一口径——检索端口仅在图含 Retrieval 节点时要求可用，其余端口缺失一律视为装配缺陷直接失败。
/// </summary>
internal static class AiNodePortsFactory
{
    /// <summary>构造节点端口集合；检索缺失且图含 Retrieval 节点时抛 <see cref="AiChatException"/>。</summary>
    public static AiNodePorts Build(AiWorkflowDsl workflow, IAiNodeModelInvoker modelInvoker,
        IAiNodeAgentRunner agentRunner, IAiToolInvoker toolInvoker,
        IEnumerable<IKnowledgeRetriever> retrievers, IAiNodeQuotaPort quota, IAiNodeContentMaskPort mask,
        IAiCitationBinder? citationBinder = null)
    {
        ArgumentNullException.ThrowIfNull(workflow);

        var retriever = retrievers.FirstOrDefault();
        if (retriever is null && workflow.Nodes.Any(static node => node.Type == AiNodeTypes.Retrieval))
        {
            throw new AiChatException(AiChatErrorCodes.RetrievalUnavailable,
                "该工作流包含知识检索节点，但知识模块未装配检索端口");
        }

        return new AiNodePorts(modelInvoker, agentRunner, toolInvoker, retriever, quota, mask, citationBinder);
    }
}
