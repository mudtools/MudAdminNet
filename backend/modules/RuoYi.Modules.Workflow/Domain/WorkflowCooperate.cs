using System.Globalization;

namespace RuoYi.Modules.Workflow.Domain;

/// <summary>多人办理模式（对应源 CooperateType 判定：nodeRatio 编码）</summary>
public enum WorkflowCooperateMode
{
    /// <summary>或签（nodeRatio = 0）：任一人办理即通过</summary>
    OrSign,

    /// <summary>会签（nodeRatio = 100）：全部通过才通过</summary>
    Countersign,

    /// <summary>票签-通过率（0 &lt; nodeRatio &lt; 100）</summary>
    VoteSignPassRatio,

    /// <summary>票签-固定通过人数（passCount=N）</summary>
    VoteSignPassCount,

    /// <summary>票签-固定驳回人数（rejectCount=N）</summary>
    VoteSignRejectCount,

    /// <summary>票签-表达式策略（spel/default 前缀）：按表达式求值判定是否结束</summary>
    Expression
}

/// <summary>
/// 会签/票签阈值判定（移植源 <c>TaskServiceImpl.cooperate</c> 的比例与人数公式）：
/// 总人数 = 待办人数 + 已通过数 + 已驳回数；通过率 = (本次通过 + 已通过) / 总人数 × 100，
/// 驳回率同理；达到阈值即"删除剩余办理人并继续流转"，未达阈值则只记录当前人并保留任务。
/// 表达式策略按 <c>spel@@表达式</c> 求值；顺签（@sequence 后缀）尚未实现，
/// 由 <see cref="FlowDefinitionRules.Structure"/> 在保存/发布期显式拒绝，避免静默退化成或签。
/// </summary>
public static class WorkflowCooperate
{
    /// <summary>票签固定通过人数前缀</summary>
    public const string PASS_COUNT_PREFIX = "passCount";

    /// <summary>票签固定驳回人数前缀</summary>
    public const string REJECT_COUNT_PREFIX = "rejectCount";

    /// <summary>顺签后缀（本端暂未实现顺签串行，仅识别以便提示）</summary>
    public const string SEQUENCE_SUFFIX = "@sequence";

    /// <summary>解析 nodeRatio 对应的办理模式</summary>
    public static WorkflowCooperateMode Parse(string? nodeRatio)
    {
        if (string.IsNullOrWhiteSpace(nodeRatio))
        {
            return WorkflowCooperateMode.OrSign;
        }

        var text = RemoveSequence(nodeRatio);
        if (text.StartsWith(PASS_COUNT_PREFIX, StringComparison.OrdinalIgnoreCase))
        {
            return WorkflowCooperateMode.VoteSignPassCount;
        }
        if (text.StartsWith(REJECT_COUNT_PREFIX, StringComparison.OrdinalIgnoreCase))
        {
            return WorkflowCooperateMode.VoteSignRejectCount;
        }
        if (text.StartsWith("spel", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("default", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("snel", StringComparison.OrdinalIgnoreCase))
        {
            return WorkflowCooperateMode.Expression;
        }
        if (!decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var ratio))
        {
            return WorkflowCooperateMode.OrSign;
        }
        if (ratio <= 0)
        {
            return WorkflowCooperateMode.OrSign;
        }
        return ratio >= 100 ? WorkflowCooperateMode.Countersign : WorkflowCooperateMode.VoteSignPassRatio;
    }

    /// <summary>是否配置了顺签后缀</summary>
    public static bool IsSequence(string? nodeRatio)
        => nodeRatio is not null && nodeRatio.TrimEnd().EndsWith(SEQUENCE_SUFFIX, StringComparison.OrdinalIgnoreCase);

    /// <summary>去掉顺签后缀</summary>
    public static string RemoveSequence(string nodeRatio)
        => IsSequence(nodeRatio)
            ? nodeRatio[..nodeRatio.TrimEnd().LastIndexOf(SEQUENCE_SUFFIX, StringComparison.OrdinalIgnoreCase)]
            : nodeRatio.Trim();

    /// <summary>
    /// 本次办理是否达到阈值（源 cooperate 的比例/人数判定）。
    /// </summary>
    /// <param name="mode">办理模式</param>
    /// <param name="nodeRatio">原始节点比例配置</param>
    /// <param name="isPass">本次是否通过</param>
    /// <param name="donePass">已通过人数（不含本次）</param>
    /// <param name="doneReject">已驳回人数（不含本次）</param>
    /// <param name="todoCount">当前待办人数（含本次办理人）</param>
    public static bool ShouldFinish(WorkflowCooperateMode mode, string? nodeRatio, bool isPass, int donePass,
        int doneReject, int todoCount, IReadOnlyDictionary<string, object?>? variables = null, IWorkflowSpelBeanResolver? beans = null)
    {
        var allNum = todoCount + donePass + doneReject;
        if (allNum <= 0)
        {
            return true;
        }

        switch (mode)
        {
            case WorkflowCooperateMode.OrSign:
                return true;
            case WorkflowCooperateMode.Countersign:
                // 会签：驳回直接结束（剩余办理人作废）；通过需全部通过
                return !isPass || donePass + 1 >= allNum;
            case WorkflowCooperateMode.VoteSignPassCount:
            {
                if (!TryParseCount(nodeRatio, out var passCount))
                {
                    return true;
                }
                return isPass
                    ? donePass + 1 >= passCount
                    : doneReject + 1 > allNum - passCount;
            }
            case WorkflowCooperateMode.VoteSignRejectCount:
            {
                if (!TryParseCount(nodeRatio, out var rejectCount))
                {
                    return true;
                }
                return !isPass
                    ? doneReject + 1 >= rejectCount
                    : donePass + 1 > allNum - rejectCount;
            }
            case WorkflowCooperateMode.VoteSignPassRatio:
            {
                if (!decimal.TryParse(RemoveSequence(nodeRatio ?? string.Empty), NumberStyles.Any,
                        CultureInfo.InvariantCulture, out var ratio))
                {
                    return true;
                }

                var passRatio = ((isPass ? 1m : 0m) + donePass) / allNum * 100m;
                var rejectRatio = ((isPass ? 0m : 1m) + doneReject) / allNum * 100m;
                // 与源端一致：通过率 >= 配置值或驳回率 > (100 - 配置值) 即结束
                return (!isPass && rejectRatio > 100m - ratio) || (isPass && passRatio >= ratio);
            }
            case WorkflowCooperateMode.Expression:
            {
                // 源端：variable 追加 skipType/passNum/rejectNum/todoNum/allNum 后交给表达式策略求值
                var voteVariables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                if (variables is not null)
                {
                    foreach (var (key, value) in variables)
                    {
                        voteVariables[key] = value;
                    }
                }
                voteVariables["skipType"] = isPass ? WorkflowSkipType.PASS : WorkflowSkipType.REJECT;
                voteVariables["passNum"] = donePass;
                voteVariables["rejectNum"] = doneReject;
                voteVariables["todoNum"] = todoCount;
                voteVariables["allNum"] = allNum;
                voteVariables["isPass"] = isPass;
                return WorkflowCondition.EvaluateExpression(ExtractExpression(nodeRatio), voteVariables, beans);
            }
            default:
                return true;
        }
    }

    /// <summary>取出票签表达式主体（去掉 spel/default/snel 前缀与 ${} 包裹）</summary>
    public static string ExtractExpression(string? nodeRatio)
    {
        if (string.IsNullOrWhiteSpace(nodeRatio))
        {
            return string.Empty;
        }

        var text = RemoveSequence(nodeRatio);
        var separator = text.IndexOf("@@", StringComparison.Ordinal);
        var body = separator >= 0 ? text[(separator + 2)..].Trim() : text;
        return WorkflowCondition.Unwrap(body);
    }

    /// <summary>解析 passCount=N / rejectCount=N 的人数</summary>
    public static bool TryParseCount(string? nodeRatio, out int count)
    {
        count = 0;
        if (string.IsNullOrWhiteSpace(nodeRatio))
        {
            return false;
        }

        var text = RemoveSequence(nodeRatio);
        var index = text.IndexOf('=');
        if (index < 0)
        {
            return false;
        }
        return int.TryParse(text[(index + 1)..].Trim(), out count) && count > 0;
    }
}
