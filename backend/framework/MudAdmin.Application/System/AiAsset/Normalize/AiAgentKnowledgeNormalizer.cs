using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System.AiAsset.Normalize;

/// <summary>知识召回配置的归一。</summary>
internal static class AiAgentKnowledgeNormalizer
{
    internal static AiAgentKnowledgeConfig Normalize(AiAgentKnowledgeConfig knowledge,
        IReadOnlyList<long>? knowledgeIds)
    {
        var sourceIds = knowledgeIds ?? knowledge.Ids ?? [];
        if (sourceIds.Count > 100)
        {
            throw new ServiceException("单个智能体最多引用 100 个知识库");
        }
        if (sourceIds.Any(id => id <= 0))
        {
            throw new ServiceException("知识库标识必须大于零");
        }
        var ids = AiAgentRefNormalizer.Ids(sourceIds);
        if (knowledge.TopK is < 1 or > 50)
        {
            throw new ServiceException("TopK 必须在 1–50 之间");
        }
        if (!double.IsFinite(knowledge.Threshold) || knowledge.Threshold is < 0 or > 1)
        {
            throw new ServiceException("知识相似度阈值必须在 0–1 之间");
        }
        if (knowledge.NoHitReply?.Length > 2_000)
        {
            throw new ServiceException("无命中回复不能超过 2000 个字符");
        }
        var rerankModelKey = knowledge.RerankModelKey?.Trim();
        if (string.IsNullOrEmpty(rerankModelKey))
        {
            rerankModelKey = null;
        }
        else
        {
            // 只校验标识格式；模型是否存在/类型是否为 Rerank 由检索期裁决并降级。
            SysAiModel.ValidateModelKey(rerankModelKey);
        }

        return knowledge with
        {
            NoHitReply = string.IsNullOrWhiteSpace(knowledge.NoHitReply) ? null : knowledge.NoHitReply,
            Ids = ids.Length == 0 ? null : ids,
            RerankModelKey = rerankModelKey,
            // 缺失/未知按默认归一（prefetch / medium），旧快照与脏草稿均可反序列化。
            RetrievalMode = AiRetrievalModes.Normalize(knowledge.RetrievalMode),
            AgenticDepth = AiAgenticDepths.Normalize(knowledge.AgenticDepth)
        };
    }
}
