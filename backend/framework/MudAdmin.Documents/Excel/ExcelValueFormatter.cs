using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Documents.Excel;

/// <summary>
/// 单元格值转换（对应源 ExcelDictConvert / readConverterExp 语义）：
/// 导出把值转标签，导入把标签转回值；解析失败时保持原样，交由后续校验暴露问题。
/// </summary>
internal static class ExcelValueFormatter
{
    /// <summary>解析 "0=正常,1=停用" 形式的转换表达式</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ParseConverterExp(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return [];
        }

        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var item in expression.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var sep = item.IndexOf('=');
            if (sep <= 0 || sep == item.Length - 1)
            {
                continue;
            }
            pairs.Add(new KeyValuePair<string, string>(item[..sep].Trim(), item[(sep + 1)..].Trim()));
        }
        return pairs;
    }

    /// <summary>值 → 展示标签（仅 readConverterExp；字典标签由调用方异步解析）</summary>
    public static string? ToLabel(string? value, ExcelColumnAttribute attribute)
    {
        if (value is null)
        {
            return null;
        }

        foreach (var (key, label) in ParseConverterExp(attribute.ReadConverterExp))
        {
            if (string.Equals(key, value, StringComparison.Ordinal))
            {
                return label;
            }
        }
        return value;
    }

    /// <summary>展示标签 → 值（仅 readConverterExp）</summary>
    public static string? ToValue(string? label, ExcelColumnAttribute attribute)
    {
        if (label is null)
        {
            return null;
        }

        foreach (var (key, text) in ParseConverterExp(attribute.ReadConverterExp))
        {
            if (string.Equals(text, label, StringComparison.Ordinal))
            {
                return key;
            }
        }
        return label;
    }
}
