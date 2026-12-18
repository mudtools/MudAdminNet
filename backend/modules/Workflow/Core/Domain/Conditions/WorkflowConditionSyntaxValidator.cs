using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>
/// 保存期语法校验：只校验是否落在受支持语法子集内，不要求变量存在，不执行 Bean。
/// 校验失败抛 <see cref="DomainException"/>，由设计器保存直接反馈给配置人。
/// </summary>
internal static class WorkflowConditionSyntaxValidator
{
    /// <summary>校验条件 DSL、spel/snel/default 与纯布尔表达式的词法与语法。</summary>
    internal static void Validate(string? condition)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            return;
        }

        var text = condition.Trim();
        var separator = text.IndexOf("@@", StringComparison.Ordinal);
        if (separator < 0)
        {
            ValidateExpression(text);
            return;
        }

        var type = text[..separator].Trim();
        var body = text[(separator + 2)..].Trim();
        switch (type.ToLowerInvariant())
        {
            case "condition-v1":
                WorkflowConditionAst.Validate(text);
                return;
            case "eq" or "ne" or "like" or "notlike" or "gt" or "ge" or "lt" or "le":
                var (name, _) = WorkflowConditionDsl.SplitBody(body);
                if (!WorkflowConditionPath.TryParse(name.TrimStart('#', '$'), out _))
                {
                    throw new DomainException($"条件路径 [{name}] 非法");
                }
                return;
            case "spel" or "snel" or "default":
                ValidateExpression(body);
                return;
            default:
                throw new DomainException($"不支持的条件表达式类型[{type}]");
        }
    }

    /// <summary>复用运行期解析器提取静态校验信息，不执行 Bean 或访问外部来源。</summary>
    internal static WorkflowConditionExpressionAnalysis AnalyzeExpression(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DomainException("条件表达式不能为空");
        }
        var parser = new WorkflowConditionExpressionParser(WorkflowConditionTemplate.Unwrap(expression.Trim()),
            null, null, validateOnly: true);
        _ = parser.Parse();
        return new WorkflowConditionExpressionAnalysis(parser.References, parser.Operands, parser.Comparisons);
    }

    /// <summary>校验布尔表达式语法（无变量上下文，Bean 与比较只做语法解析不做求值）</summary>
    internal static void ValidateExpression(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DomainException("条件表达式不能为空");
        }
        _ = new WorkflowConditionExpressionParser(WorkflowConditionTemplate.Unwrap(expression.Trim()), null, null,
            validateOnly: true).Parse();
    }

    /// <summary>
    /// 校验赋值模板语法（<see cref="WorkflowConditionTemplate.EvaluateTemplate"/> 的保存期口径）：
    /// <c>${变量}</c>、<c>#{表达式}</c>、混合模板与纯表达式均需非空且语法合法。
    /// </summary>
    internal static void ValidateTemplate(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DomainException("赋值表达式不能为空");
        }

        var text = expression.Trim();
        if (WorkflowConditionTemplate.IsWrapped(text, "${") || WorkflowConditionTemplate.IsWrapped(text, "#{"))
        {
            ValidateTemplateSegment(text[0], text[2..^1], text);
            return;
        }

        if (!text.Contains("${", StringComparison.Ordinal) && !text.Contains("#{", StringComparison.Ordinal))
        {
            ValidateExpression(text);
            return;
        }

        var index = 0;
        while (index < text.Length)
        {
            var current = text[index];
            if ((current == '#' || current == '$') && index + 1 < text.Length && text[index + 1] == '{')
            {
                var end = WorkflowConditionExpressionLexer.FindTemplateEnd(text, index + 2);
                if (end < 0)
                {
                    throw new DomainException($"表达式模板缺少右括号[{text}]");
                }
                ValidateTemplateSegment(current, text[(index + 2)..end], text);
                index = end + 1;
                continue;
            }
            index++;
        }
    }

    private static void ValidateTemplateSegment(char prefix, string inner, string expression)
    {
        var body = inner.Trim();
        if (body.Length == 0)
        {
            throw new DomainException($"表达式模板内容不能为空[{expression}]");
        }
        if (prefix == '#')
        {
            ValidateExpression(body);
        }
    }
}

