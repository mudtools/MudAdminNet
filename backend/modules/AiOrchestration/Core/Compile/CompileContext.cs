using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 编译校验上下文：聚合节点、边、变量与问题累积，替代校验规则之间的三元组长参数传递；
/// 各领域规则按职责读写本对象，编译器只负责装配规则链与结果收口。
/// </summary>
public sealed class CompileContext(AiWorkflowDsl dsl)
{
    /// <summary>归一化后的待编译 DSL。</summary>
    public AiWorkflowDsl Dsl { get; } = dsl ?? throw new ArgumentNullException(nameof(dsl));

    /// <summary>节点身份与参数校验产物（key=nodeId）。</summary>
    public Dictionary<string, AiCompiledNode> Nodes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>边语义校验产物（顺序同 DSL）。</summary>
    public List<AiCompiledEdge> Edges { get; set; } = [];

    /// <summary>变量声明校验产物（key=变量名）。</summary>
    public Dictionary<string, AiWorkflowVariable> Variables { get; set; } = new(StringComparer.Ordinal);

    /// <summary>表达式/模板可见根集合（节点 id + 变量名 + 保留根）。</summary>
    public HashSet<string> AllowedRoots { get; set; } = new(StringComparer.Ordinal);

    /// <summary>编译期问题累积（保存/发布拒绝矩阵）。</summary>
    public List<AiOrchestrationCompileIssue> Issues { get; } = [];

    /// <summary>登记一条编译问题（与编译器同口径）。</summary>
#pragma warning disable CA1822 // 规则链统一以上下文为入口读取，保留实例形态
    public AiOrchestrationCompileIssue Issue(string nodeId, string field, string code, string message)
        => AiCompileRuleSupport.Issue(nodeId, field, code, message);
#pragma warning restore CA1822
}
