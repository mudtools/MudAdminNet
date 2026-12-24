using System.Globalization;
using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Expressions;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;

/// <summary>
/// 分支门统一选路：四类门共用「按出边声明顺序求值、首个命中即互斥命中、无条件默认边兜底」的语义。
/// Condition 走通用表达式；Switch/Categorize/Scored 走 <see cref="AiGateConditions"/> 声明的专用短语法。
/// 处理器与宏内子图调度器都调用本方法，避免同一路由语义出现第二份实现。
/// </summary>
internal static class AiBranchGateEvaluator
{
    /// <summary>求值并返回执行数据；未命中且无默认边时 NextNodeId 为 null（由调度器收敛）。</summary>
    public static async Task<AiNodeExecutionData> EvaluateAsync(
        AiCompiledNode node,
        AiNodeExecutionContext context,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(context);

        return node.Type switch
        {
            AiNodeTypes.Switch => await EvalEqualityAsync(node, context, ct).ConfigureAwait(false),
            AiNodeTypes.Categorize => await EvalKeywordAsync(node, context, ct).ConfigureAwait(false),
            AiNodeTypes.Scored => await EvalBandAsync(node, context, ct).ConfigureAwait(false),
            _ => EvalCondition(context)
        };
    }

    private static AiNodeExecutionData EvalCondition(AiNodeExecutionContext context)
    {
        var evaluator = new AiExpressionEvaluator(context.Run.Clock);

        foreach (var edge in context.Outgoing)
        {
            if (string.IsNullOrWhiteSpace(edge.Condition))
            {
                continue;
            }

            var parsed = AiExpressionParser.TryParse(edge.Condition, AiWorkflowCompileCodes.ConditionSyntax);
            if (parsed is null)
            {
                throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ConditionEvalFailed,
                    $"条件表达式无法解析：{edge.Condition}");
            }

            try
            {
                if (!AiExpressionEvaluator.IsTruthy(evaluator.Evaluate(parsed, context.Resolve)))
                {
                    continue;
                }
            }
            catch (AiExpressionException exception)
            {
                throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ConditionEvalFailed,
                    $"{exception.Message}（条件：{edge.Condition}）");
            }

            return Matched(edge);
        }

        return DefaultOrFail(context);
    }

    private static async Task<AiNodeExecutionData> EvalEqualityAsync(
        AiCompiledNode node, AiNodeExecutionContext context, CancellationToken ct)
    {
        var source = await context.RenderAsync(node.StringParam("source"), ct).ConfigureAwait(false);
        foreach (var edge in context.Outgoing)
        {
            if (string.IsNullOrWhiteSpace(edge.Condition))
            {
                continue;
            }

            if (!AiGateConditions.TryParseEquality(edge.Condition, out var literal))
            {
                throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ConditionEvalFailed,
                    $"Switch 条件不是合法的 eq 字面值：{edge.Condition}");
            }

            if (EqualityMatches(literal, source))
            {
                return Matched(edge);
            }
        }

        return DefaultOrFail(context);
    }

    private static async Task<AiNodeExecutionData> EvalKeywordAsync(
        AiCompiledNode node, AiNodeExecutionContext context, CancellationToken ct)
    {
        var text = await context.RenderAsync(node.StringParam("text"), ct).ConfigureAwait(false);
        foreach (var edge in context.Outgoing)
        {
            if (string.IsNullOrWhiteSpace(edge.Condition))
            {
                continue;
            }

            if (!AiGateConditions.TryParseKeyword(edge.Condition, out var keyword))
            {
                throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ConditionEvalFailed,
                    $"Categorize 条件不是合法的关键字：{edge.Condition}");
            }

            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return Matched(edge);
            }
        }

        return DefaultOrFail(context);
    }

    private static async Task<AiNodeExecutionData> EvalBandAsync(
        AiCompiledNode node, AiNodeExecutionContext context, CancellationToken ct)
    {
        var rendered = await context.RenderAsync(node.StringParam("score"), ct).ConfigureAwait(false);
        if (!double.TryParse(rendered, NumberStyles.Float, CultureInfo.InvariantCulture, out var score))
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ConditionEvalFailed,
                $"Scored 评分不是数值：{rendered}");
        }

        foreach (var edge in context.Outgoing)
        {
            if (string.IsNullOrWhiteSpace(edge.Condition))
            {
                continue;
            }

            if (!AiGateConditions.TryParseBand(edge.Condition, out var min, out var max))
            {
                throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ConditionEvalFailed,
                    $"Scored 条件不是合法的 band 区间：{edge.Condition}");
            }

            if (score >= min && (max is null || score < max.Value))
            {
                return Matched(edge);
            }
        }

        return DefaultOrFail(context);
    }

    private static bool EqualityMatches(JsonElement literal, string rendered)
    {
        switch (literal.ValueKind)
        {
            case JsonValueKind.Number:
                return double.TryParse(rendered, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                       && Math.Abs(number - literal.GetDouble()) < 1e-9;

            case JsonValueKind.True:
            case JsonValueKind.False:
                return bool.TryParse(rendered, out var flag)
                       && flag == literal.GetBoolean();

            default:
                return string.Equals(literal.GetString(), rendered, StringComparison.Ordinal);
        }
    }

    private static AiNodeExecutionData Matched(AiCompiledEdge edge)
        => new($"matched: {edge.Condition}", NextNodeId: edge.To);

    private static AiNodeExecutionData DefaultOrFail(AiNodeExecutionContext context)
    {
        foreach (var edge in context.Outgoing)
        {
            if (string.IsNullOrWhiteSpace(edge.Condition))
            {
                return new AiNodeExecutionData("default", NextNodeId: edge.To);
            }
        }

        return new AiNodeExecutionData("no_match");
    }
}
