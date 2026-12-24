namespace MudAdmin.Modules.AiOrchestration.Expressions;

/// <summary>表达式语法树节点（仅白名单子集：字面量、变量路径、只读函数、逻辑/比较/算术运算）。</summary>
public abstract record AiExpressionNode;

/// <summary>字面量：null / bool / number(long 或 double) / string。</summary>
public sealed record AiLiteralNode(object? Value) : AiExpressionNode;

/// <summary>变量路径：根标识符 + 选择器序列（<c>.</c> 字段或 <c>[key]</c> 下标）。</summary>
public sealed record AiVariablePathNode(string Root, IReadOnlyList<string> Selectors) : AiExpressionNode;

/// <summary>只读白名单函数调用。</summary>
public sealed record AiFunctionCallNode(string Name, IReadOnlyList<AiExpressionNode> Arguments) : AiExpressionNode;

/// <summary>一元运算 <c>!</c> / <c>-</c>。</summary>
public sealed record AiUnaryNode(string Operator, AiExpressionNode Operand) : AiExpressionNode;

/// <summary>二元运算：逻辑、比较与算术（&amp;&amp;、||、==、!=、&lt;、&lt;=、&gt;、&gt;=、+、-、*、/、%）。</summary>
public sealed record AiBinaryNode(string Operator, AiExpressionNode Left, AiExpressionNode Right) : AiExpressionNode;

/// <summary>表达式编译失败（语法错误或未知引用）；中文消息供接口直接回显。</summary>
public sealed class AiExpressionException(string code, string message) : Exception(message)
{
    /// <summary>问题码（<see cref="Api.Contracts.Ai.AiWorkflowCompileCodes"/>）。</summary>
    public string Code { get; } = code;
}
