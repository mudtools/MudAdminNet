using TokenKind = MudAdmin.Modules.Workflow.Domain.Conditions.WorkflowConditionExpressionLexer.TokenKind;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>
/// 引用提取：收集表达式中引用的变量名（函数名、字面量、Bean 调用与保留字除外），供公式引用/循环校验。
/// </summary>
internal static class WorkflowConditionReferenceExtractor
{
    internal static IReadOnlySet<string> ExtractReferences(string? expression)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(expression))
        {
            return result;
        }
        CollectReferences(WorkflowConditionTemplate.Unwrap(expression.Trim()), result);
        return result;
    }

    private static void CollectReferences(string expression, HashSet<string> result)
    {
        var tokens = WorkflowConditionExpressionLexer.Tokenize(expression);
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Kind == TokenKind.Template)
            {
                CollectReferences(token.Text[1..].Trim(), result);
                continue;
            }
            if (token.Kind != TokenKind.Identifier || token.Text.StartsWith('@'))
            {
                continue;
            }
            if (index + 1 < tokens.Count && tokens[index + 1].Kind == TokenKind.LeftParen)
            {
                continue; // 函数名
            }
            var name = token.Text.TrimStart('#', '$');
            if (name.Length > 0)
            {
                result.Add(name);
            }
        }
    }
}
