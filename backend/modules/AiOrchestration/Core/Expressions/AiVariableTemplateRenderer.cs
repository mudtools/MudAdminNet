using System.Text;

namespace MudAdmin.Modules.AiOrchestration.Expressions;

/// <summary>模板渲染结果：渲染后的文本 + 未解析占位告警（FR-A.7：未知变量保留原样并记 Warning）。</summary>
public sealed record AiTemplateRenderResult(string Text, IReadOnlyList<string> Warnings)
{
    /// <summary>无告警快捷构造。</summary>
    public static AiTemplateRenderResult Clean(string text) => new(text, []);
}

/// <summary>
/// 变量模板引擎（FR-A.7）：仅白名单变量替换 + 只读函数，不执行任意表达式/脚本。
/// 占位语法 <c>{{path}}</c> 与 <c>{{fn(a, b)}}</c>；未知变量或求值失败时保留原占位并记录告警，
/// 由上层决定是否升级为编译错误（条件边不允许未知引用）。
/// </summary>
public sealed class AiVariableTemplateRenderer(TimeProvider timeProvider)
{
    private const string Open = "{{";
    private const string Close = "}}";

    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly AiExpressionEvaluator _evaluator = new(timeProvider);

    /// <summary>渲染模板；<paramref name="resolve"/> 返回 null 视为未知引用。</summary>
    public AiTemplateRenderResult Render(string? template, AiValueResolver resolve)
    {
        if (string.IsNullOrEmpty(template))
        {
            return AiTemplateRenderResult.Clean(string.Empty);
        }

        var builder = new StringBuilder(template.Length);
        var warnings = new List<string>();
        var index = 0;
        while (index < template.Length)
        {
            var open = template.IndexOf(Open, index, StringComparison.Ordinal);
            if (open < 0)
            {
                builder.Append(template, index, template.Length - index);
                break;
            }

            builder.Append(template, index, open - index);
            var close = template.IndexOf(Close, open + Open.Length, StringComparison.Ordinal);
            if (close < 0)
            {
                // 未闭合占位：按字面量保留，避免静默吞掉用户内容
                builder.Append(template, open, template.Length - open);
                warnings.Add($"存在未闭合的模板占位（缺少 {Close}），已按字面量保留");
                break;
            }

            var inner = template.Substring(open + Open.Length, close - open - Open.Length).Trim();
            if (!TryRenderPlaceholder(inner, resolve, builder, warnings))
            {
                builder.Append(template, open, close + Close.Length - open);
            }

            index = close + Close.Length;
        }

        return new AiTemplateRenderResult(builder.ToString(), warnings);
    }

    /// <summary>渲染单个占位内容；失败返回 false（保留原占位）。</summary>
    public bool TryRenderPlaceholder(string inner, AiValueResolver resolve, StringBuilder builder, ICollection<string> warnings)
    {
        if (inner.Length == 0)
        {
            warnings.Add("存在空的模板占位 {{}}");
            return false;
        }

        var node = AiExpressionParser.TryParse(inner, Api.Contracts.Ai.AiWorkflowCompileCodes.TemplateReferenceUnknown);
        if (node is null)
        {
            warnings.Add($"模板表达式无法解析，已保留原占位：{inner}");
            return false;
        }

        try
        {
            var value = _evaluator.Evaluate(node, resolve);
            if (value is null && node is AiVariablePathNode path)
            {
                warnings.Add($"未知变量或空值，已保留原占位：{path.Root}");
                return false;
            }

            builder.Append(AiExpressionFunctions.AsString(value));
            return true;
        }
        catch (AiExpressionException exception)
        {
            warnings.Add($"{exception.Message}，已保留原占位：{inner}");
            return false;
        }
    }
}
