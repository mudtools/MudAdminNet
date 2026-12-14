using System.Globalization;
using System.Text.Json;

using MudAdmin.Api.Contracts.Workflow;

namespace MudAdmin.Modules.Workflow.Ai;

/// <summary>
/// 对话代填字段的类型白名单与取值归一（docs/PRD/工作流AI工具与智能体改造方案.md R-1）：
/// 只放行文本/数字/布尔/日期时间/静态枚举；表格、子表单、级联、附件、富文本、人员部门、
/// 字典与远程数据源一律不代填，由调用方返回 <c>process_requires_manual_form</c>。
/// </summary>
internal static class WorkflowStartProposalFieldRule
{
    // 错误码统一由 Contracts 声明，模块与 AI 适配器共用同一组字面量。
    /// <summary>必填缺失错误码</summary>
    public const string MissingRequiredCode = WorkflowProposalCodes.MissingRequiredField;

    /// <summary>存在无法代填控件错误码</summary>
    public const string ManualFormCode = WorkflowProposalCodes.ProcessRequiresManualForm;

    /// <summary>取值格式或枚举越界错误码</summary>
    public const string InvalidArgumentsCode = WorkflowProposalCodes.InvalidArguments;

    private static readonly string[] AbsoluteDateFormats =
    [
        "yyyy-MM-dd", "yyyy/MM/dd", "yyyy.MM.dd", "yyyyMMdd"
    ];

    private static readonly string[] AbsoluteDateTimeFormats =
    [
        "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy/MM/dd HH:mm:ss",
        "yyyy/MM/dd HH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm"
    ];

    private const string DateFormat = "yyyy-MM-dd";
    private const string DateTimeFormat = "yyyy-MM-ddTHH:mm:ss";

    /// <summary>该字段是否允许模型代填（服务端托管、复合容器与复杂控件一律否）。</summary>
    public static bool IsDelegatable(WorkflowFieldDescriptor field)
    {
        if (field.ServerOwned || field.ValueShape == WorkflowFieldValueShapes.Composite)
        {
            return false;
        }

        return field.ControlType switch
        {
            "input" or "textarea" => field.ValueType == WorkflowFieldValueTypes.Text
                                     && field.ValueShape == WorkflowFieldValueShapes.Scalar,
            "inputNumber" or "rate" => field.ValueType == WorkflowFieldValueTypes.Number
                                       && field.ValueShape == WorkflowFieldValueShapes.Scalar,
            "switch" => field.ValueType == WorkflowFieldValueTypes.Boolean
                        && field.ValueShape == WorkflowFieldValueShapes.Scalar,
            "datePicker" or "timePicker" => field.ValueShape == WorkflowFieldValueShapes.Scalar
                                            && field.ValueType is WorkflowFieldValueTypes.Date
                                                or WorkflowFieldValueTypes.DateTime,
            "radio" or "select" or "checkbox" => field.Options is { Count: > 0 },
            _ => false
        };
    }

    /// <summary>
    /// 归一化并校验单个字段值；空值返回 normalized=null 且不视为错误（必填判定由调用方负责）。
    /// </summary>
    public static bool TryNormalize(WorkflowFieldDescriptor field, object? raw, DateTime now,
        out object? normalized, out string? error)
    {
        var value = Unwrap(raw);
        if (IsEmpty(value))
        {
            normalized = null;
            error = null;
            return true;
        }

        var kind = field.ValueShape == WorkflowFieldValueShapes.MultiSelect
                   || field.ControlType == "checkbox"
            ? "multiSelect"
            : DescribeScalar(field);
        switch (kind)
        {
            case "text":
                normalized = Text(value);
                error = normalized is null ? $"字段「{field.Title}」的值必须是文本" : null;
                return error is null;
            case "number":
                if (Measure(value) is { } number)
                {
                    normalized = number;
                    error = null;
                    return true;
                }
                error = $"字段「{field.Title}」的值必须是数字";
                normalized = null;
                return false;
            case "boolean":
                if (bool.TryParse(Text(value)?.Trim(), out var flag))
                {
                    normalized = flag;
                    error = null;
                    return true;
                }
                error = $"字段「{field.Title}」的值必须是 true 或 false";
                normalized = null;
                return false;
            case "date":
            case "datetime":
                if (TryResolveDate(Text(value)!, now, withTime: field.ValueType == WorkflowFieldValueTypes.DateTime,
                        out var resolved, out var dateError))
                {
                    normalized = resolved;
                    error = null;
                    return true;
                }
                error = $"字段「{field.Title}」的日期格式无法识别（{(dateError ?? "格式不正确")}）";
                normalized = null;
                return false;
            case "singleSelect":
                if (MatchOption(field, value) is { } single)
                {
                    normalized = single;
                    error = null;
                    return true;
                }
                error = $"字段「{field.Title}」的取值不在选项范围内";
                normalized = null;
                return false;
            case "multiSelect":
                if (ToArray(value) is not { } items)
                {
                    error = $"字段「{field.Title}」的值必须是数组";
                    normalized = null;
                    return false;
                }
                var matched = new List<object?>();
                foreach (var item in items)
                {
                    if (MatchOption(field, item) is { } optionValue)
                    {
                        matched.Add(optionValue);
                    }
                    else
                    {
                        error = $"字段「{field.Title}」的取值不在选项范围内";
                        normalized = null;
                        return false;
                    }
                }
                normalized = matched;
                error = null;
                return true;
            default:
                error = $"字段「{field.Title}」不支持对话填写";
                normalized = null;
                return false;
        }
    }

    /// <summary>字段标题（含路径）用于拼接可读错误。</summary>
    public static string Describe(WorkflowFieldDescriptor field) => $"{field.Title}（{field.Path}）";

    private static string DescribeScalar(WorkflowFieldDescriptor field) => field.ControlType switch
    {
        "inputNumber" or "rate" => "number",
        "switch" => "boolean",
        "datePicker" or "timePicker" => field.ValueType == WorkflowFieldValueTypes.DateTime
            ? "datetime"
            : "date",
        "radio" or "select" or "checkbox" => field.ValueShape == WorkflowFieldValueShapes.MultiSelect
            ? "multiSelect"
            : "singleSelect",
        _ => "text"
    };

    private static object? MatchOption(WorkflowFieldDescriptor field, object? value)
    {
        foreach (var option in field.Options ?? [])
        {
            if (Equals(NormalizeOption(option.Value), NormalizeOptionValue(value)))
            {
                return option.Value;
            }
        }
        return null;
    }

    private static object? NormalizeOption(object? value) => value switch
    {
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
        JsonElement { ValueKind: JsonValueKind.Number } element
            => element.TryGetDecimal(out var number) ? number : element.GetRawText(),
        JsonElement { ValueKind: JsonValueKind.True } => true,
        JsonElement { ValueKind: JsonValueKind.False } => false,
        JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
        _ => value
    };

    private static object? NormalizeOptionValue(object? value)
    {
        var unwrapped = Unwrap(value);
        return unwrapped switch
        {
            string text => text.Trim(),
            bool flag => flag,
            _ => Measure(unwrapped) ?? unwrapped
        };
    }

    private static object? Unwrap(object? value) => value switch
    {
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
        JsonElement { ValueKind: JsonValueKind.Number } element
            => element.TryGetDecimal(out var number) ? number : element.GetRawText(),
        JsonElement { ValueKind: JsonValueKind.True } => true,
        JsonElement { ValueKind: JsonValueKind.False } => false,
        JsonElement { ValueKind: JsonValueKind.Array } element
            => element.EnumerateArray().Select(item => Unwrap(item)).ToList(),
        JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
        _ => value
    };

    private static bool IsEmpty(object? value) => value switch
    {
        null => true,
        string text => string.IsNullOrWhiteSpace(text),
        System.Collections.ICollection collection => collection.Count == 0,
        _ => false
    };

    private static string? Text(object? value) => value switch
    {
        string text => text,
        bool flag => flag ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        double number when double.IsFinite(number) => number.ToString(CultureInfo.InvariantCulture),
        _ => null
    };

    private static decimal? Measure(object? value) => value switch
    {
        decimal number => number,
        int number => number,
        long number => number,
        short number => number,
        byte number => number,
        double number when double.IsFinite(number) => Convert.ToDecimal(number, CultureInfo.InvariantCulture),
        float number when float.IsFinite(number) => Convert.ToDecimal(number, CultureInfo.InvariantCulture),
        string text when decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            => parsed,
        _ => null
    };

    private static List<object?>? ToArray(object? value) => value switch
    {
        System.Collections.IEnumerable enumerable when value is not string
            => enumerable.Cast<object?>().ToList(),
        _ => null
    };

    private static bool TryResolveDate(string text, DateTime now, bool withTime, out string normalized,
        out string? error)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            normalized = string.Empty;
            error = "日期为空";
            return false;
        }

        foreach (var format in AbsoluteDateFormats.Concat(withTime ? AbsoluteDateTimeFormats : []))
        {
            if (DateTime.TryParseExact(trimmed, format, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var absolute))
            {
                normalized = withTime
                    ? absolute.ToString(DateTimeFormat, CultureInfo.InvariantCulture)
                    : absolute.ToString(DateFormat, CultureInfo.InvariantCulture);
                error = null;
                return true;
            }
        }

        var baseDate = ResolveRelativeBase(trimmed, now, withTime, out error);
        if (baseDate is null)
        {
            normalized = string.Empty;
            return false;
        }

        normalized = withTime
            ? baseDate.Value.ToString(DateTimeFormat, CultureInfo.InvariantCulture)
            : baseDate.Value.ToString(DateFormat, CultureInfo.InvariantCulture);
        return true;
    }

    private static DateTime? ResolveRelativeBase(string text, DateTime now, bool withTime, out string? error)
    {
        var day = now.Date;
        var time = now.TimeOfDay;
        DateTime? shifted = text switch
        {
            "今天" or "今日" => day,
            "明天" or "明日" => day.AddDays(1),
            "后天" or "后日" => day.AddDays(2),
            "昨天" or "昨日" => day.AddDays(-1),
            "现在" or "此刻" => now,
            _ => null
        };
        if (shifted is null)
        {
            var digits = new string(text.Where(char.IsDigit).ToArray());
            var suffixIndex = text.IndexOf("天", StringComparison.Ordinal);
            if (digits.Length > 0 && suffixIndex > 0)
            {
                var amount = int.Parse(digits, CultureInfo.InvariantCulture);
                shifted = text.Contains("前", StringComparison.Ordinal) ? day.AddDays(-amount) : day.AddDays(amount);
            }
        }

        if (shifted is null)
        {
            error = "请使用绝对日期（如 2026-12-31）";
            return null;
        }

        error = null;
        if (!withTime && text is not ("现在" or "此刻"))
        {
            return shifted.Value.Date;
        }
        return text is "现在" or "此刻" ? shifted.Value : shifted.Value.Date + time;
    }
}
