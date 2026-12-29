using System.Globalization;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>
/// 在线表单单据编号填充：发起时取号覆盖客户端值，办理时沿用历史值。
/// 隐藏字段不取号（避免空耗号），客户端提交的编号一律丢弃。
/// </summary>
public static partial class WorkflowFormBillCodes
{
    /// <summary>发布前校验：每个单据编号字段都必须选择可用的编码规则</summary>
    public static async Task EnsurePublishableAsync(string? formContent, IBillCodeGenerator generator,
        CancellationToken cancellationToken)
    {
        foreach (var field in WorkflowFormRuleValidator.ExtractBillCodeFields(formContent))
        {
            var ruleCode = RequireRuleCode(field);
            try
            {
                await generator.EnsureUsableAsync(ruleCode, cancellationToken);
            }
            catch (DomainException error)
            {
                throw new DomainException($"单据编号字段 {field.Field} 的编码规则不可用：{error.Message}");
            }
            catch (ServiceException error)
            {
                throw new ServiceException(error.Code,
                    $"单据编号字段 {field.Field} 的编码规则不可用：{error.Message}");
            }
        }
    }

    /// <summary>发起取号：丢弃客户端值，按可见的单据编号字段逐个取号</summary>
    public static async Task<Dictionary<string, object?>?> IssueAsync(string? formContent,
        Dictionary<string, object?>? data, IReadOnlyCollection<string> hiddenFields,
        IBillCodeGenerator generator, CancellationToken cancellationToken)
    {
        var fields = VisibleFields(formContent, hiddenFields);
        if (fields.Length == 0)
        {
            return data;
        }

        data ??= new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            data.Remove(field.Field);
        }
        var variables = TopLevelVariables(data);
        foreach (var field in fields)
        {
            var result = await generator.NextAsync(new BillCodeRequest(RequireRuleCode(field), variables),
                cancellationToken);
            data[field.Field] = result.Code;
        }
        return data;
    }

    /// <summary>办理沿用：历史值优先；历史缺失时补生成一次并记 Warning（不改号）</summary>
    public static async Task<Dictionary<string, object?>?> PreserveAsync(string? formContent,
        Dictionary<string, object?>? data, IReadOnlyCollection<string> hiddenFields,
        IReadOnlyDictionary<string, object?>? previous, IBillCodeGenerator generator,
        ILogger logger, CancellationToken cancellationToken)
    {
        var fields = VisibleFields(formContent, hiddenFields);
        if (fields.Length == 0)
        {
            return data;
        }

        data ??= new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            data.Remove(field.Field);
        }
        var variables = TopLevelVariables(data);
        foreach (var field in fields)
        {
            if (previous is not null
                && WorkflowFormRuleValidator.TryGetValueByPath(previous, field.Field, out var existing)
                && !IsBlank(existing))
            {
                data[field.Field] = existing;
                continue;
            }

            Log.LogWarning1(logger, field.Field);
            var result = await generator.NextAsync(new BillCodeRequest(RequireRuleCode(field), variables),
                cancellationToken);
            data[field.Field] = result.Code;
        }
        return data;
    }

    private static WorkflowFormRuleValidator.BillCodeField[] VisibleFields(string? formContent,
        IReadOnlyCollection<string> hiddenFields)
        => WorkflowFormRuleValidator.ExtractBillCodeFields(formContent)
            .Where(field => !hiddenFields.Contains(field.Field))
            .ToArray();

    private static string RequireRuleCode(WorkflowFormRuleValidator.BillCodeField field)
        => string.IsNullOrWhiteSpace(field.RuleCode)
            ? throw new DomainException($"单据编号字段 {field.Field} 未配置编码规则")
            : field.RuleCode.Trim();

    /// <summary>取号变量只取表单顶层标量（字符串/数字/布尔），数组、对象与嵌套路径视为缺失</summary>
    private static Dictionary<string, string?>? TopLevelVariables(IReadOnlyDictionary<string, object?> data)
    {
        var variables = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, value) in data)
        {
            if (ScalarText(value) is { } text)
            {
                variables[key] = text;
            }
        }
        return variables.Count == 0 ? null : variables;
    }

    private static string? ScalarText(object? value) => value switch
    {
        null => null,
        string text => text,
        bool flag => flag ? "true" : "false",
        int number => number.ToString(CultureInfo.InvariantCulture),
        long number => number.ToString(CultureInfo.InvariantCulture),
        short number => number.ToString(CultureInfo.InvariantCulture),
        byte number => number.ToString(CultureInfo.InvariantCulture),
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        double number when double.IsFinite(number) => number.ToString(CultureInfo.InvariantCulture),
        float number when float.IsFinite(number) => number.ToString(CultureInfo.InvariantCulture),
        JsonElement element => element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        },
        _ => null
    };

    private static bool IsBlank(object? value) => value switch
    {
        null => true,
        string text => string.IsNullOrWhiteSpace(text),
        JsonElement element => element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            || (element.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(element.GetString())),
        _ => false
    };

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "单据编号字段 {Field} 在历史表单数据中缺失，办理时补生成一次")]
        public static partial void LogWarning1(ILogger logger, string field);
    }
}
