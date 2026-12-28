using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Install;
using MudAdmin.Modules.AiOrchestration.ReadModels;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Templates;

/// <summary>
/// 「从模板创建」套用映射：把种子声明的模板复制为草稿入参，模板与用户草稿彻底解耦。
/// <para>
/// 本类型只做纯映射，不落库、不调用草稿命令——模块受分层约束不得引用 <c>MudAdmin.Application</c>，
/// 前端拿到 <see cref="SysAiAgentDraftBo"/> 后仍走既有 <c>POST ai/agent/draft</c> 唯一写入入口。
/// </para>
/// <para>
/// 知识库口径：<paramref name="AiAgentTemplateApplyRequest.KnowledgeIds"/> 非空时替换 Retrieval 节点参数中的
/// 字符串占位 ID（<c>"0"</c>），并作为草稿的知识引用入参；未含占位的检索节点保持模板原值。
/// </para>
/// </summary>
public static class AiAgentTemplateApplier
{
    /// <summary>默认智能体标识后缀格式（协调世界时，秒级，避免同一模板连续套用互相撞键）。</summary>
    private const string AgentKeySuffixFormat = "yyMMddHHmmss";

    /// <summary>生成既有草稿端点可直接接收的预填载荷。</summary>
    public static SysAiAgentDraftBo BuildDraft(SysAiAgentTemplate template, AiAgentTemplateApplyRequest request,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(request);

        var knowledgeIds = NormalizeKnowledgeIds(request.KnowledgeIds);
        var workflow = ReplaceRetrievalPlaceholders(AiAgentTemplateReadModel.ParseWorkflow(template), knowledgeIds);
        var config = AiAgentTemplateReadModel.ParseDraftConfig(template) with { Workflow = workflow };

        return new SysAiAgentDraftBo
        {
            AgentKey = ResolveAgentKey(template, request.AgentKey, nowUtc),
            Name = string.IsNullOrWhiteSpace(request.Name) ? template.Name : request.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? template.Description
                : request.Description.Trim(),
            ConfigJson = AiAgentConfigJson.Serialize(config),
            KnowledgeIds = knowledgeIds
        };
    }

    /// <summary>过滤非法 ID 并去重排序，保证关系表入参与 DSL 参数口径一致。</summary>
    private static long[] NormalizeKnowledgeIds(IReadOnlyList<long>? knowledgeIds)
        => knowledgeIds?
            .Where(static id => id > 0)
            .Distinct()
            .OrderBy(static id => id)
            .ToArray() ?? [];

    private static string ResolveAgentKey(SysAiAgentTemplate template, string? requested, DateTime nowUtc)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            return requested.Trim();
        }

        var suffix = nowUtc.ToString(AgentKeySuffixFormat, CultureInfo.InvariantCulture);
        return $"{template.TemplateKey}-{suffix}";
    }

    private static AiWorkflowDsl? ReplaceRetrievalPlaceholders(AiWorkflowDsl? workflow, long[] knowledgeIds)
    {
        if (workflow is null || knowledgeIds.Length == 0)
        {
            return workflow;
        }

        var changed = false;
        var nodes = new List<AiWorkflowNode>(workflow.Nodes.Count);
        foreach (var node in workflow.Nodes)
        {
            var replaced = ReplaceNode(node, knowledgeIds);
            if (!ReferenceEquals(replaced, node))
            {
                changed = true;
            }

            nodes.Add(replaced);
        }

        return changed ? workflow with { Nodes = nodes } : workflow;
    }

    private static AiWorkflowNode ReplaceNode(AiWorkflowNode node, long[] knowledgeIds)
    {
        if (node.Type != AiNodeTypes.Retrieval || node.Params is not { ValueKind: JsonValueKind.Object } parameters)
        {
            return node;
        }

        if (!parameters.TryGetProperty("knowledgeIds", out var property) || property.ValueKind != JsonValueKind.Array)
        {
            return node;
        }

        var keepsTemplateValue = true;
        foreach (var element in property.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.String
                && string.Equals(element.GetString(), AiAgentTemplateSeeds.PlaceholderKnowledgeIdText, StringComparison.Ordinal))
            {
                keepsTemplateValue = false;
                break;
            }
        }

        if (keepsTemplateValue)
        {
            return node;
        }

        var updated = JsonObject.Parse(parameters.GetRawText())
            ?? throw new ServiceException($"模板检索节点 {node.NodeId} 的参数不是 JSON 对象");
        updated["knowledgeIds"] = JsonSerializer.SerializeToNode(
            knowledgeIds.Select(static id => id.ToString(CultureInfo.InvariantCulture)).ToArray(), JsonDefaults.Storage);
        return node with { Params = JsonSerializer.SerializeToElement(updated, JsonDefaults.Storage) };
    }
}
