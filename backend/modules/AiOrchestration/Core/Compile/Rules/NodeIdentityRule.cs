using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiOrchestration.Compile.Rules;

/// <summary>
/// 节点身份与参数规则：nodeId 合法性与唯一性、组件描述符存在性、沙箱总闸、paramSchema 校验；
/// 产出 <see cref="CompileContext.Nodes"/>，供后续规则按 nodeId 引用。
/// </summary>
internal sealed class NodeIdentityRule(
    IAiNodeComponentRegistry components,
    IOptionsMonitor<AiSandboxOptions> sandboxOptions) : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        var nodes = new Dictionary<string, AiCompiledNode>(StringComparer.Ordinal);
        foreach (var node in context.Dsl.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.NodeId))
            {
                context.Issues.Add(context.Issue(node.NodeId, "nodeId", AiWorkflowCompileCodes.NodeIdMissing, "节点缺少 nodeId"));
                continue;
            }

            if (!AiCompileRuleSupport.NodeIdPattern.IsMatch(node.NodeId))
            {
                context.Issues.Add(context.Issue(node.NodeId, "nodeId", AiWorkflowCompileCodes.NodeIdMalformed,
                    $"nodeId 非法：{node.NodeId}（须为字母/下划线开头的 1~64 位标识）"));
                continue;
            }

            if (nodes.ContainsKey(node.NodeId))
            {
                context.Issues.Add(context.Issue(node.NodeId, "nodeId", AiWorkflowCompileCodes.NodeIdDuplicate,
                    $"nodeId 重复：{node.NodeId}"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(node.Name))
            {
                context.Issues.Add(context.Issue(node.NodeId, "name", AiWorkflowCompileCodes.NodeNameMissing, "节点名称为空"));
            }

            var descriptor = components.Find(node.Type);
            if (descriptor is null)
            {
                context.Issues.Add(context.Issue(node.NodeId, "type", AiWorkflowCompileCodes.NodeTypeUnknown,
                    $"未知节点类型：{node.Type}"));
                continue;
            }

            // Code 节点运行期依赖沙箱端口：总闸关闭时编译拒绝，避免发布后每个运行都失败
            if (node.Type == AiNodeTypes.Code && !sandboxOptions.CurrentValue.Enabled)
            {
                context.Issues.Add(context.Issue(node.NodeId, "type", AiWorkflowCompileCodes.SandboxDisabled,
                    "代码沙箱未启用（Ai:Sandbox:Enabled=false），无法发布含代码节点的编排图"));
            }

            if (node.Params is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) })
            {
                context.Issues.Add(context.Issue(node.NodeId, "params", AiWorkflowCompileCodes.NodeParamsNotObject,
                    $"节点参数必须是 JSON 对象（当前 {node.Params.Value.ValueKind}）"));
            }
            else
            {
                foreach (var problem in AiNodeParamSchema.Validate(descriptor.ParamSchema, node.Params))
                {
                    context.Issues.Add(context.Issue(node.NodeId, ToParamField(problem.Path),
                        AiCompileRuleSupport.MapParamCode(problem.Code), problem.Message));
                }
            }

            nodes[node.NodeId] = new AiCompiledNode(node.NodeId, node.Type, node.Name, node.Params,
                descriptor, node.ParentId);
        }

        context.Nodes = nodes;
    }

    /// <summary>把 JSON Schema 路径（如 <c>$.knowledgeIds[0]</c>）映射为编译问题字段（params 前缀）。</summary>
    private static string ToParamField(string path) => path switch
    {
        "$" => "params",
        _ when path.StartsWith("$.", StringComparison.Ordinal) => "params." + path[2..],
        _ => "params." + path.TrimStart('$')
    };
}
