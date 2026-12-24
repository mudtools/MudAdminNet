using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 拓扑构建：把已通过拒绝矩阵校验的 DSL 装配为执行器可直接消费的 <see cref="AiCompiledWorkflow"/>。
/// 与校验同处编译器，保证「保存/发布的唯一权威」——执行路径不重新解析原始 JSON、不再做二次类型推断。
/// </summary>
public sealed partial class AiWorkflowCompiler
{
    /// <summary>
    /// 构建可执行拓扑。DSL 未通过编译校验时抛出 <see cref="AiWorkflowCompileException"/>（含全部问题定位）。
    /// </summary>
    public AiCompiledWorkflow BuildExecutable(AiWorkflowDsl dsl)
    {
        var result = Compile(dsl);
        if (!result.Success)
        {
            throw new AiWorkflowCompileException(result.Issues);
        }

        var normalized = AiWorkflowDslCodec.Normalize(dsl ?? throw new ArgumentNullException(nameof(dsl)));
        var nodes = new List<AiCompiledNode>(normalized.Nodes.Count);
        foreach (var node in normalized.Nodes)
        {
            var descriptor = _components.Find(node.Type)
                ?? throw new InvalidOperationException($"节点 {node.NodeId} 的类型 {node.Type} 未注册组件描述符");
            nodes.Add(new AiCompiledNode(node.NodeId, node.Type, node.Name, node.Params, descriptor,
                node.ParentId));
        }

        var begin = nodes.FirstOrDefault(static node => node.Type == AiNodeTypes.Begin)
            ?? throw new InvalidOperationException("编排图缺少 Begin 节点");

        var terminals = nodes
            .Where(node => !normalized.Edges.Any(edge => edge.From == node.NodeId))
            .ToList();

        var edges = new List<AiCompiledEdge>(normalized.Edges.Count);
        foreach (var edge in normalized.Edges)
        {
            edges.Add(new AiCompiledEdge(edge.From, edge.To, edge.Kind, edge.Condition, edge.DataFrom));
        }

        return new AiCompiledWorkflow(normalized, nodes, edges, begin, terminals,
            AiWorkflowDslCodec.SemanticHash(normalized));
    }
}

/// <summary>DSL 校验失败：保存/发布期拒绝，构建期兜底（正常路径不应到达）。</summary>
public sealed class AiWorkflowCompileException(IReadOnlyList<AiOrchestrationCompileIssue> issues)
    : Exception($"编排 DSL 编译失败（{issues.Count} 个问题）")
{
    /// <summary>全部问题定位（节点 id + 字段 + 错误码）。</summary>
    public IReadOnlyList<AiOrchestrationCompileIssue> Issues { get; } = issues;
}
