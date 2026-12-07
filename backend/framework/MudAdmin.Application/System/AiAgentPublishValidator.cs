using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>
/// 发布校验的唯一事实源：发布命令与发布体检端点共用，避免两套规则漂移。
/// 只读取依赖并返回诊断，不写库、不改状态。
/// </summary>
public sealed class AiAgentPublishValidator(
    ISysAiAgentRepository repository,
    ISysAiPromptRepository promptRepository,
    IAiModelCatalog modelCatalog,
    IAiAgentMcpStore mcpStore,
    IAiKnowledgeCatalog? knowledgeCatalog = null,
    IAiKnowledgeBindingAuthorizer? knowledgeBindingAuthorizer = null,
    IAiMcpServerDirectory? mcpServerDirectory = null)
{
    public async Task<AiAgentPublishValidation> ValidateAsync(SysAiAgent agent, SysAiAgentVersion version,
        CancellationToken ct = default)
    {
        var issues = new List<AiAgentPublishIssue>();
        var draft = AiAgentConfigCodec.Parse(new SysAiAgentDraftBo
        {
            ConfigJson = version.ConfigJson,
            KnowledgeIds = await repository.GetKnowledgeIdsAsync(version.Id, ct)
        });

        var promptSnapshot = await ResolvePromptAsync(draft, version, issues, ct);
        var model = await ResolveModelAsync(draft, issues, ct);
        await ValidateKnowledgeAsync(draft.Knowledge, draft.Knowledge?.Ids ?? [], issues, ct);
        await ValidateMcpAsync(version.Id, issues, ct);

        return new AiAgentPublishValidation(draft, promptSnapshot, model, new AiAgentPublishCheckResult(issues));
    }

    private async Task<AiAgentPromptSnapshot?> ResolvePromptAsync(AiAgentDraftConfig draft, SysAiAgentVersion version,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var frozenPrompt = AiAgentConfigCodec.GetFrozenPrompt(version.ConfigJson);
        if (frozenPrompt is not null)
        {
            return frozenPrompt;
        }
        var promptKey = draft.Prompt?.PromptKey;
        if (string.IsNullOrWhiteSpace(promptKey))
        {
            issues.Add(Blocking("prompt_missing", "智能体未配置提示词"));
            return null;
        }
        var prompt = await promptRepository.GetByKeyAsync(promptKey, ct);
        if (prompt is null)
        {
            issues.Add(Blocking("prompt_missing", $"提示词'{promptKey}'不存在或已删除"));
            return null;
        }
        if (draft.Prompt?.Version is { } expectedVersion && prompt.Version != expectedVersion)
        {
            // 文案必须给出 current/pinned 两个版本号：只说"已更新"用户既不知道差在哪，也不知道该改成什么
            issues.Add(Blocking("prompt_version_conflict",
                $"提示词「{prompt.Name}」已更新到 v{prompt.Version}，当前草稿锁定 v{expectedVersion}；"
                + "请刷新后改选『最新版本』，或先确认改版内容再发布"));
            return null;
        }
        return new AiAgentPromptSnapshot(prompt.PromptKey, prompt.Version ?? 1, prompt.Content);
    }

    private async Task<AiModelCatalogItem?> ResolveModelAsync(AiAgentDraftConfig draft,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var model = await modelCatalog.FindAsync(draft.ModelKey, ct);
        if (model is null || !model.Enabled)
        {
            issues.Add(Blocking("model_unavailable", $"模型'{draft.ModelKey}'不存在或未启用"));
            return null;
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(Blocking("model_type_invalid", "智能体只能使用 Chat 类型模型"));
            return null;
        }
        return model;
    }

    private async Task ValidateKnowledgeAsync(AiAgentKnowledgeConfig? knowledge, IReadOnlyList<long> knowledgeIds,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        if (knowledgeIds.Count == 0)
        {
            return;
        }
        if (knowledgeBindingAuthorizer is null || knowledgeCatalog is null)
        {
            issues.Add(Blocking("knowledge_module_missing", "知识库模块未启用，无法发布绑定了知识库的智能体"));
            return;
        }

        // 重排只影响排序质量而非正确性，缺失不阻断发布；多库召回更容易出现跨库分数不可比。
        if (knowledge is { RecallEnabled: true } && knowledgeIds.Count >= 2
            && string.IsNullOrWhiteSpace(knowledge.RerankModelKey))
        {
            issues.Add(Warning("knowledge_rerank_suggested",
                "绑定了多个知识库但未配置重排模型，多库召回的排序质量可能不稳定；建议配置 Rerank 模型"));
        }

        try
        {
            await knowledgeBindingAuthorizer.EnsureCanBindAsync(knowledgeIds, ct);
        }
        catch (ServiceException ex)
        {
            issues.Add(Blocking("knowledge_forbidden", ex.Message));
        }

        var health = await knowledgeCatalog.GetHealthAsync(knowledgeIds, ct);
        foreach (var item in health)
        {
            if (!item.Exists || !item.Enabled)
            {
                issues.Add(Blocking("knowledge_unavailable",
                    $"知识库不存在或已停用：#{item.KnowledgeId} {item.Name}"));
                continue;
            }
            if (!item.EmbeddingModelEnabled)
            {
                issues.Add(Blocking("knowledge_embedding_disabled",
                    $"知识库「{item.Name}」的 Embedding 模型已停用，运行期将无法召回"));
            }
            else if (item.EmbeddingDimension <= 0)
            {
                issues.Add(Blocking("knowledge_embedding_dimension",
                    $"知识库「{item.Name}」的 Embedding 模型未声明维度，运行期无法向量检索"));
            }
            if (item.ReadyDocumentCount == 0)
            {
                issues.Add(Warning("knowledge_documents_empty",
                    $"知识库「{item.Name}」当前无可召回文档"));
            }
            if (item.FailedDocumentCount > 0)
            {
                issues.Add(Warning("knowledge_documents_failed",
                    $"知识库「{item.Name}」有 {item.FailedDocumentCount} 个文档索引失败"));
            }
            if (item.SyncingDocumentCount > 0)
            {
                issues.Add(Warning("knowledge_documents_syncing",
                    $"知识库「{item.Name}」有 {item.SyncingDocumentCount} 个文档正在索引，发布后可能暂时召回不全"));
            }
        }
    }

    private async Task ValidateMcpAsync(long agentVersionId, List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var serverIds = await mcpStore.GetServerIdsAsync(agentVersionId, ct);
        if (serverIds.Count == 0)
        {
            return;
        }
        if (mcpServerDirectory is null)
        {
            issues.Add(Blocking("mcp_module_missing", "MCP 服务模块未启用，无法发布绑定了 MCP 服务的智能体"));
            return;
        }
        var enabled = (await mcpServerDirectory.ListEnabledAsync(ct)).Select(server => server.Id).ToHashSet();
        var unavailable = serverIds.Where(id => !enabled.Contains(id)).ToArray();
        if (unavailable.Length > 0)
        {
            issues.Add(Blocking("mcp_unavailable", $"MCP 服务不存在或已停用：{string.Join("、", unavailable)}"));
        }
    }

    private static AiAgentPublishIssue Blocking(string code, string message)
        => new(code, AiAgentPublishIssueLevels.Blocking, message);

    private static AiAgentPublishIssue Warning(string code, string message)
        => new(code, AiAgentPublishIssueLevels.Warning, message);
}

public sealed record AiAgentPublishValidation(AiAgentDraftConfig Draft, AiAgentPromptSnapshot? Prompt,
    AiModelCatalogItem? Model, AiAgentPublishCheckResult Check);
