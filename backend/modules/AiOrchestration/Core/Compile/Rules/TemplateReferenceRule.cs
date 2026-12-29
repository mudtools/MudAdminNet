using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Expressions;

namespace MudAdmin.Modules.AiOrchestration.Compile.Rules;

/// <summary>
/// 模板引用规则：节点 params 内全部字符串的 <c>{{ ... }}</c> 占位闭合性、表达式语法与引用根校验。
/// </summary>
internal sealed class TemplateReferenceRule : IAiCompileRule
{
    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        foreach (var node in context.Nodes.Values)
        {
            if (node.Params is not { ValueKind: JsonValueKind.Object } parameters)
            {
                continue;
            }

            var roots = AiCompileRuleSupport.WithInputMapRoots(node, context.AllowedRoots);
            foreach (var property in parameters.EnumerateObject())
            {
                WalkStrings(context, property.Value, node.NodeId, $"params.{property.Name}", roots);
            }
        }
    }

    private static void WalkStrings(CompileContext context, JsonElement value, string nodeId, string path,
        IReadOnlySet<string> allowedRoots)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                ValidateTemplate(context, value.GetString(), nodeId, path, allowedRoots);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                {
                    WalkStrings(context, item, nodeId, path, allowedRoots);
                }

                break;
            case JsonValueKind.Object:
                foreach (var child in value.EnumerateObject())
                {
                    WalkStrings(context, child.Value, nodeId, $"{path}.{child.Name}", allowedRoots);
                }

                break;
        }
    }

    private static void ValidateTemplate(CompileContext context, string? text, string nodeId, string path,
        IReadOnlySet<string> allowedRoots)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var index = 0;
        while (index < text.Length)
        {
            var open = text.IndexOf("{{", index, StringComparison.Ordinal);
            if (open < 0)
            {
                return;
            }

            var close = text.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                context.Issues.Add(context.Issue(nodeId, path, AiWorkflowCompileCodes.TemplateReferenceUnknown,
                    "模板存在未闭合占位（缺少 }}），已拒绝保存"));
                return;
            }

            var inner = text.Substring(open + 2, close - open - 2).Trim();
            if (inner.Length > 0)
            {
                var parser = new AiExpressionParser(inner, AiWorkflowCompileCodes.TemplateReferenceUnknown);
                try
                {
                    var parsed = parser.Parse();
                    var (roots, functions) = AiExpressionEvaluator.CollectReferences(parsed);
                    foreach (var function in functions)
                    {
                        if (!AiExpressionFunctions.Names.Contains(function, StringComparer.OrdinalIgnoreCase))
                        {
                            context.Issues.Add(context.Issue(nodeId, path, AiWorkflowCompileCodes.TemplateReferenceUnknown,
                                $"模板引用了未声明的只读函数：{function}"));
                        }
                    }

                    foreach (var root in roots)
                    {
                        if (!allowedRoots.Contains(root))
                        {
                            context.Issues.Add(context.Issue(nodeId, path, AiWorkflowCompileCodes.TemplateReferenceUnknown,
                                $"模板引用了未知变量或节点输出：{root}"));
                        }
                    }
                }
                catch (AiExpressionException exception)
                {
                    context.Issues.Add(context.Issue(nodeId, path, exception.Code, exception.Message));
                }
            }

            index = close + 2;
        }
    }
}
