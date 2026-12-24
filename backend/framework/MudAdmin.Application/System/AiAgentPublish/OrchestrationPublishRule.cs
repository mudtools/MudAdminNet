using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Domain.AI;

namespace MudAdmin.Application.System.AiAgentPublish;

/// <summary>
/// 编排发布体检（FR-A.3）：<c>graph</c> 模式的发布快照必须经 <c>modules/AiOrchestration</c> 的
/// 唯一编译器校验，并把编译器拒绝矩阵原样映射为发布阻断项（携带节点 id + 字段）。
/// 编译通过后补做节点级静态断言：工具已授权、节点模型存在/启用/Chat、节点声明的模型能力
/// （结构化输出/视觉/工具/推理）与模型资产声明一致。<c>config</c> 模式不参与本规则。
/// </summary>
internal sealed class OrchestrationPublishRule(
    IEnumerable<IAiWorkflowCompilePort> compilePorts,
    IAiModelCatalog modelCatalog,
    IEnumerable<IAiToolGrantProvider> toolGrantProviders) : IAiAgentPublishRule
{
    private readonly IAiWorkflowCompilePort? _compilePort =
        AiCapabilityResolver.SingleOrNone(compilePorts, "编排编译端口");

    private readonly IAiToolGrantProvider? _toolGrantProvider =
        AiCapabilityResolver.SingleOrNone(toolGrantProviders, "工具有效授权");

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

        // 唯一权威校验：与保存/画布即时校验共用同一编译器，此处不复制任何编译规则
        var compiled = _compilePort.Compile(context.Draft.Workflow);
        if (!compiled.Success)
        {
            issues.AddRange(compiled.Issues.Select(item => AiAgentPublishIssues.Blocking(
                item.Code, item.Message, item.NodeId, item.Field)));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        HashSet<string>? grantedToolKeys = _toolGrantProvider is null
            ? null
            : (await _toolGrantProvider.ListAsync(ct))
                .Select(entry => entry.ToolKey)
                .ToHashSet(StringComparer.Ordinal);

        var workflow = context.Draft.Workflow!;
        foreach (var node in workflow.Nodes)
        {
            if (string.Equals(node.Type, AiNodeTypes.Tool, StringComparison.Ordinal))
            {
                ValidateToolNode(node, grantedToolKeys, issues);
                continue;
            }
            if (string.Equals(node.Type, AiNodeTypes.Llm, StringComparison.Ordinal))
            {
                await ValidateModelNodeAsync(node, modelCatalog, llm: true, issues, ct);
                continue;
            }
            if (string.Equals(node.Type, AiNodeTypes.Agent, StringComparison.Ordinal))
            {
                await ValidateModelNodeAsync(node, modelCatalog, llm: false, issues, ct);
            }
        }

        return AiAgentPublishRuleResult.WithIssues(issues);
    }

    /// <summary>Tool 节点：引用的工具键必须在全量已授权集合中，否则运行期会出现“节点可见但工具不可用”。</summary>
    private static void ValidateToolNode(AiWorkflowNode node, HashSet<string>? grantedToolKeys,
        List<AiAgentPublishIssue> issues)
    {
        var toolName = StringParam(node, "toolName");
        if (grantedToolKeys is null || string.IsNullOrWhiteSpace(toolName))
        {
            // 编译器已保证 toolName 必填；未装配授权端口时跳过（与技能规则同口径，不阻断）
            return;
        }
        if (!grantedToolKeys.Contains(toolName))
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_tool_not_granted",
                $"工具节点「{node.Name}」引用的工具未授权给任何角色：{toolName}",
                node.NodeId, "params.toolName"));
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
                $"节点「{node.Name}」引用的模型不存在或未启用：{modelKey}",
                node.NodeId, "params.modelKey"));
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

        if (llm && RequiresReasoning(node) && !model.SupportsReasoning)
        {
            issues.Add(AiAgentPublishIssues.Blocking("node_model_capability_missing",
                $"节点「{node.Name}」声明了推理档位/思考输出，但模型'{modelKey}'不支持推理能力",
                node.NodeId, "params.reasoningEffort"));
        }

        if (!llm)
        {
            var usesTools = ArrayCount(node, "toolNames") > 0 || BoolParam(node, "allowWriteTools");
            if (usesTools && !model.SupportsTools)
            {
                issues.Add(AiAgentPublishIssues.Blocking("node_model_capability_missing",
                    $"节点「{node.Name}」声明了工具调用，但模型'{modelKey}'不支持工具能力",
                    node.NodeId, "params.toolNames"));
            }
        }
    }

    /// <summary>推理需求判定：reasoningEffort 非空，或 reasoningOutput 需要输出思考内容（delta/full）。</summary>
    private static bool RequiresReasoning(AiWorkflowNode node)
    {
        if (!string.IsNullOrWhiteSpace(StringParam(node, "reasoningEffort")))
        {
            return true;
        }
        var output = StringParam(node, "reasoningOutput");
        return string.Equals(output, "delta", StringComparison.OrdinalIgnoreCase)
            || string.Equals(output, "full", StringComparison.OrdinalIgnoreCase);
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
}
