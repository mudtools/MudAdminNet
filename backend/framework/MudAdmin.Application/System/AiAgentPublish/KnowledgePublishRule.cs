using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.Application.System;

namespace MudAdmin.Application.System;

/// <summary>绑定知识库时的发布校验：模块能力、授权、重排提示与各库健康告警。</summary>
internal sealed class KnowledgePublishRule(
    IEnumerable<IAiKnowledgeCatalog> knowledgeCatalogs,
    IAiKnowledgeBindingAuthorizer knowledgeBindingAuthorizer) : IAiAgentPublishRule
{
    private readonly IAiKnowledgeCatalog? _knowledgeCatalog =
        AiCapabilityResolver.SingleOrNone(knowledgeCatalogs, "知识库目录");

    public async Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
    {
        var issues = new List<AiAgentPublishIssue>();
        var knowledgeIds = context.KnowledgeIds;
        if (knowledgeIds.Count == 0)
        {
            //  ：Agentic 模式下未绑定知识库不阻断发布，但必须提示——否则模型会拿到检索工具却无库可查
            if (string.Equals(AiRetrievalModes.Normalize(context.Draft.Knowledge?.RetrievalMode),
                    AiRetrievalModes.Agentic, StringComparison.Ordinal))
            {
                issues.Add(AiAgentPublishIssues.Warning("knowledge_bindings_empty",
                    "智能体配置为 Agentic 检索模式但未绑定任何知识库，运行期将无资料可检索；"
                        + "请绑定知识库或改用普通检索模式"));
            }
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        var knowledgeCatalog = _knowledgeCatalog;
        if (knowledgeCatalog is null)
        {
            issues.Add(AiAgentPublishIssues.Blocking("knowledge_module_missing",
                "知识库模块未启用，无法发布绑定了知识库的智能体"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        // 重排只影响排序质量而非正确性，缺失不阻断发布；多库召回更容易出现跨库分数不可比。
        if (context.Draft.Knowledge is { RecallEnabled: true } knowledge && knowledgeIds.Count >= 2
            && string.IsNullOrWhiteSpace(knowledge.RerankModelKey))
        {
            issues.Add(AiAgentPublishIssues.Warning("knowledge_rerank_suggested",
                "绑定了多个知识库但未配置重排模型，多库召回的排序质量可能不稳定；建议配置 Rerank 模型"));
        }

        try
        {
            await knowledgeBindingAuthorizer.EnsureCanBindAsync(knowledgeIds, ct);
        }
        catch (ServiceException ex)
        {
            issues.Add(AiAgentPublishIssues.Blocking("knowledge_forbidden", ex.Message));
        }

        var health = await knowledgeCatalog.GetHealthAsync(knowledgeIds, ct);
        foreach (var item in health)
        {
            if (!item.Exists || !item.Enabled)
            {
                issues.Add(AiAgentPublishIssues.Blocking("knowledge_unavailable",
                    $"知识库不存在或已停用：#{item.KnowledgeId} {item.Name}"));
                continue;
            }
            if (!item.EmbeddingModelEnabled)
            {
                issues.Add(AiAgentPublishIssues.Blocking("knowledge_embedding_disabled",
                    $"知识库「{item.Name}」的 Embedding 模型已停用，运行期将无法召回"));
            }
            else if (item.EmbeddingDimension <= 0)
            {
                issues.Add(AiAgentPublishIssues.Blocking("knowledge_embedding_dimension",
                    $"知识库「{item.Name}」的 Embedding 模型未声明维度，运行期无法向量检索"));
            }
            if (item.ReadyDocumentCount == 0)
            {
                issues.Add(AiAgentPublishIssues.Warning("knowledge_documents_empty",
                    $"知识库「{item.Name}」当前无可召回文档"));
            }
            if (item.FailedDocumentCount > 0)
            {
                issues.Add(AiAgentPublishIssues.Warning("knowledge_documents_failed",
                    $"知识库「{item.Name}」有 {item.FailedDocumentCount} 个文档索引失败"));
            }
            if (item.SyncingDocumentCount > 0)
            {
                issues.Add(AiAgentPublishIssues.Warning("knowledge_documents_syncing",
                    $"知识库「{item.Name}」有 {item.SyncingDocumentCount} 个文档正在索引，发布后可能暂时召回不全"));
            }
        }

        return AiAgentPublishRuleResult.WithIssues(issues);
    }
}
