using System.Globalization;
using MudAdmin.Application.System;
using System.Text.Json;
using MudAdmin.Application.System;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Application.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 编排发布体检：<c>graph</c> 模式的发布快照必须经唯一编译器校验，并把编译问题映射为发布阻断项。
/// 编译通过后补做节点级断言：普通工具存在性与角色授权、模型存在/Chat/能力位一致，以及
/// 子智能体（非自引用、非 graph）、MCP 服务、知识库健康度与重排模型的资产有效性。资产端口未装配时跳过对应项。
/// </summary>
internal sealed class OrchestrationPublishRule(
    IEnumerable<IAiWorkflowCompilePort> compilePorts,
    IAiModelCatalog modelCatalog,
    IEnumerable<IAiToolGrantProvider> toolGrantProviders,
    IEnumerable<IAiToolCatalog>? toolCatalogs = null,
    IEnumerable<IAiAgentRuntimeReader>? agentRuntimeReaders = null,
    IEnumerable<IAiMcpServerDirectory>? mcpServerDirectories = null,
    IEnumerable<IAiKnowledgeCatalog>? knowledgeCatalogs = null) : IAiAgentPublishRule
{
    private readonly IAiWorkflowCompilePort? _compilePort =
        AiCapabilityResolver.SingleOrNone(compilePorts, "编排编译端口");

    private readonly IAiToolGrantProvider? _toolGrantProvider =
        AiCapabilityResolver.SingleOrNone(toolGrantProviders, "工具有效授权");

    private readonly IAiToolCatalog? _toolCatalog =
        AiCapabilityResolver.SingleOrNone(toolCatalogs ?? [], "工具目录");

    private readonly IAiAgentRuntimeReader? _agentRuntimeReader =
        AiCapabilityResolver.SingleOrNone(agentRuntimeReaders ?? [], "智能体运行时快照读取");

    private readonly IAiMcpServerDirectory? _mcpServerDirectory =
        AiCapabilityResolver.SingleOrNone(mcpServerDirectories ?? [], "MCP 服务目录");

    private readonly IAiKnowledgeCatalog? _knowledgeCatalog =
        AiCapabilityResolver.SingleOrNone(knowledgeCatalogs ?? [], "知识库目录");

    public async Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
    {
        if (!string.Equals(context.Draft.OrchestrationMode, AiOrchestrationModes.Graph, StringComparison.Ordinal))
        {
            return AiAgentPublishRuleResult.Empty;
        }

        var issues = new List<AiAgentPublishIssue>();
        if (_compilePort is null)
        {
            issues.Add(AiAgentPublishIssues.Blocking("orchestration_module_missing",
                "编排模块未启用，无法发布 graph 模式智能体"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        var compiled = _compilePort.Compile(context.Draft.Workflow);
        if (!compiled.Success)
        {
            issues.AddRange(compiled.Issues.Select(item => AiAgentPublishIssues.Blocking(
                item.Code, item.Message, item.NodeId, item.Field)));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        HashSet<string>? grantedToolKeys = _toolGrantProvider is null
            ? null
            : (await _toolGrantProvider.ListAsync(ct)).Select(entry => entry.ToolKey).ToHashSet(StringComparer.Ordinal);

        Dictionary<string, AiToolDescriptor>? normalToolsByName = null;
        if (_toolCatalog is not null)
        {
            normalToolsByName = (await _toolCatalog.ListAsync(ct))
                .Where(descriptor => AiToolKeys.IsNormalToolKey(descriptor.ToolKey))
                .GroupBy(descriptor => descriptor.Name, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        }

        var workflow = context.Draft.Workflow!;
        foreach (var node in workflow.Nodes)
        {
            if (string.Equals(node.Type, AiNodeTypes.Tool, StringComparison.Ordinal))
            {
                if (normalToolsByName is not null)
                {
                    ValidateToolNames(node, StringParam(node, "toolName") is { Length: > 0 } toolName ? [toolName] : [],
                        normalToolsByName, grantedToolKeys, "params.toolName", issues);
                }
            }
            else if (string.Equals(node.Type, AiNodeTypes.Llm, StringComparison.Ordinal))
            {
                await ValidateModelNodeAsync(node, modelCatalog, llm: true, issues, ct);
            }
            else if (string.Equals(node.Type, AiNodeTypes.Agent, StringComparison.Ordinal))
            {
                await ValidateModelNodeAsync(node, modelCatalog, llm: false, issues, ct);
                if (normalToolsByName is not null
                    && !string.Equals(StringParam(node, "toolMode"), AiNodeToolModes.All, StringComparison.Ordinal))
                {
                    ValidateToolNames(node, StringArrayParam(node, "toolNames"), normalToolsByName,
                        grantedToolKeys, "params.toolNames", issues);
                }
                await ValidateSubAgentsAsync(node, context.Agent.Id, issues, ct);
                await ValidateMcpServersAsync(node, issues, ct);
            }
            else if (string.Equals(node.Type, AiNodeTypes.Retrieval, StringComparison.Ordinal))
            {
                await ValidateKnowledgeAsync(node, issues, ct);
                await ValidateRerankModelAsync(node, issues, ct);
            }
        }

        return AiAgentPublishRuleResult.WithIssues(issues);
    }

    private static void ValidateToolNames(AiWorkflowNode node, IReadOnlyList<string> toolNames,
        Dictionary<string, AiToolDescriptor> normalToolsByName, HashSet<string>? grantedToolKeys,
        string field, List<AiAgentPublishIssue> issues)
    {
        foreach (var name in toolNames.Distinct(StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }
            if (!normalToolsByName.TryGetValue(name, out var tool))
            {
                issues.Add(AiAgentPublishIssues.Blocking("node_tool_unavailable",
                    $"节点「{node.Name}」引用的普通工具不存在：{name}", node.NodeId, field));
            }
            else if (tool.RequiresGrant && grantedToolKeys is not null && !grantedToolKeys.Contains(tool.ToolKey))
            {
                issues.Add(AiAgentPublishIssues.Blocking("node_tool_not_granted",
                    $"节点「{node.Name}」引用的工具未授权给任何角色：{tool.DisplayName}（{name}）", node.NodeId, field));
            }
        }
    }

    private async Task ValidateSubAgentsAsync(AiWorkflowNode node, long currentAgentId,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        if (_agentRuntimeReader is null)
        {
            return;
        }
        var ids = LongIdArrayParam(node, "subAgentIds", allowZero: false).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var published = await _agentRuntimeReader.ListPublishedByIdsAsync(ids, null, ct);
        var byId = published.GroupBy(static sub => sub.AgentId)
            .ToDictionary(static group => group.Key, static group => group.First());
        foreach (var id in ids)
        {
            if (id == currentAgentId)
            {
                issues.Add(AiAgentPublishIssues.Blocking("node_subagent_self_reference",
                    $"节点「{node.Name}」不能把当前智能体自身声明为子智能体：{id}", node.NodeId, "params.subAgentIds"));
            }
            else if (!byId.TryGetValue(id, out var match)
                     || string.Equals(match.Config.OrchestrationMode, AiOrchestrationModes.Graph,
                         StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(AiAgentPublishIssues.Blocking("node_subagent_unavailable",
                    $"节点「{node.Name}」引用的子智能体未发布、不可见或为编排图模式：{id}", node.NodeId, "params.subAgentIds"));
            }
        }
    }

    private async Task ValidateMcpServersAsync(AiWorkflowNode node,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        if (_mcpServerDirectory is null)
        {
            return;
        }
        var ids = LongIdArrayParam(node, "mcpServerIds", allowZero: false).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var enabledIds = (await _mcpServerDirectory.ListEnabledAsync(ct)).Select(static server => server.Id)
            .ToHashSet();
        foreach (var id in ids.Where(id => !enabledIds.Contains(id)))
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_mcp_unavailable",
                $"节点「{node.Name}」引用的 MCP 服务不存在或未启用：{id}", node.NodeId, "params.mcpServerIds"));
        }
    }

    private async Task ValidateKnowledgeAsync(AiWorkflowNode node,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        if (_knowledgeCatalog is null)
        {
            return;
        }
        // allowZero=true 让未绑定模板占位 "0" 进入健康查询并以不存在阻断，避免带病发布
        var ids = LongIdArrayParam(node, "knowledgeIds", allowZero: true).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var healthById = (await _knowledgeCatalog.GetHealthAsync(ids, ct))
            .GroupBy(static health => health.KnowledgeId)
            .ToDictionary(static group => group.Key, static group => group.First());
        foreach (var id in ids)
        {
            if (!healthById.TryGetValue(id, out var health) || !health.Exists || !health.Enabled)
            {
                issues.Add(AiAgentPublishIssues.Blocking("node_knowledge_unavailable",
                    $"节点「{node.Name}」引用的知识库不存在或未启用：{id}", node.NodeId, "params.knowledgeIds"));
            }
        }
    }

    private async Task ValidateRerankModelAsync(AiWorkflowNode node,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var rerankKey = StringParam(node, "rerankModelKey");
        if (string.IsNullOrWhiteSpace(rerankKey))
        {
            return;
        }

        var model = await modelCatalog.FindAsync(rerankKey, ct);
        if (model is null || !model.Enabled)
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_rerank_model_unavailable",
                $"节点「{node.Name}」引用的重排模型不存在或未启用：{rerankKey}", node.NodeId, "params.rerankModelKey"));
        }
        else if (!string.Equals(model.ModelType, AiModelTypes.Rerank, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_model_type_invalid",
                $"节点「{node.Name}」只能使用 Rerank 类型重排模型，当前为{model.ModelType}：{rerankKey}",
                node.NodeId, "params.rerankModelKey"));
        }
    }

    /// <summary>LLM/Agent 节点：模型存在启用且为 Chat，并按节点声明核对模型能力位。</summary>
    private static async Task ValidateModelNodeAsync(AiWorkflowNode node, IAiModelCatalog modelCatalog,
        bool llm, List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var modelKey = StringParam(node, "modelKey");
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return;
        }

        var model = await modelCatalog.FindAsync(modelKey, ct);
        if (model is null || !model.Enabled)
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_model_unavailable",
                $"节点「{node.Name}」引用的模型不存在或未启用：{modelKey}", node.NodeId, "params.modelKey"));
            return;
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_model_type_invalid",
                $"节点「{node.Name}」只能使用 Chat 类型模型，当前为{model.ModelType}：{modelKey}",
                node.NodeId, "params.modelKey"));
            return;
        }

        if (HasParam(node, "structuredOutput") && !model.SupportsStructuredOutput)
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_model_capability_missing",
                $"节点「{node.Name}」声明了结构化输出，但模型'{modelKey}'不支持该能力",
                node.NodeId, "params.structuredOutput"));
        }

        if (llm && BoolParam(node, "visualAttachments") && !model.SupportsVision)
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_model_capability_missing",
                $"节点「{node.Name}」声明了图片附件，但模型'{modelKey}'不支持视觉输入",
                node.NodeId, "params.visualAttachments"));
        }

        if (ReasoningField(node) is { } reasoningField && !model.SupportsReasoning)
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_model_capability_missing",
                $"节点「{node.Name}」声明了推理档位/思考输出，但模型'{modelKey}'不支持推理能力",
                node.NodeId, reasoningField));
        }

        if (!llm && ToolUsageField(node) is { } toolField && !model.SupportsTools)
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_model_capability_missing",
                $"节点「{node.Name}」声明了工具调用，但模型'{modelKey}'不支持工具能力", node.NodeId, toolField));
        }
    }

    private static string? ToolUsageField(AiWorkflowNode node)
    {
        if (string.Equals(StringParam(node, "toolMode"), AiNodeToolModes.All, StringComparison.Ordinal))
        {
            return "params.toolMode";
        }
        if (ArrayCount(node, "toolNames") > 0)
        {
            return "params.toolNames";
        }
        if (ArrayCount(node, "subAgentIds") > 0)
        {
            return "params.subAgentIds";
        }
        return ArrayCount(node, "mcpServerIds") > 0 ? "params.mcpServerIds" : null;
    }

    private static string? ReasoningField(AiWorkflowNode node)
    {
        var effort = StringParam(node, "reasoningEffort");
        if (!string.IsNullOrWhiteSpace(effort) && !string.Equals(effort, "none", StringComparison.OrdinalIgnoreCase))
        {
            return "params.reasoningEffort";
        }
        var output = StringParam(node, "reasoningOutput");
        return !string.IsNullOrWhiteSpace(output) && !string.Equals(output, "none", StringComparison.OrdinalIgnoreCase)
            ? "params.reasoningOutput"
            : null;
    }

    private static string? StringParam(AiWorkflowNode node, string name)
    {
        if (node.Params is not { } parameters
            || !parameters.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }
        return value.GetString();
    }

    private static bool BoolParam(AiWorkflowNode node, string name)
        => node.Params is { } parameters
           && parameters.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.True;

    private static bool HasParam(AiWorkflowNode node, string name)
        => node.Params is { } parameters && parameters.TryGetProperty(name, out _);

    private static int ArrayCount(AiWorkflowNode node, string name)
        => node.Params is { } parameters
           && parameters.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Array
            ? value.GetArrayLength()
            : 0;

    private static string[] StringArrayParam(AiWorkflowNode node, string name)
        => node.Params is { } parameters
           && parameters.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
                .Where(static item => item.ValueKind == JsonValueKind.String)
                .Select(static item => item.GetString()!)
                .ToArray()
            : [];

    private static List<long> LongIdArrayParam(AiWorkflowNode node, string name, bool allowZero)
    {
        var ids = new List<long>();
        if (node.Params is not { } parameters
            || !parameters.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Array)
        {
            return ids;
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String
                && long.TryParse(item.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && (allowZero ? id >= 0 : id > 0))
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}
