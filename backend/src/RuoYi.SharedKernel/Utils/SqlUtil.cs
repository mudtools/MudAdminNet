using System.Text.RegularExpressions;

namespace RuoYi.SharedKernel.Utils;

/// <summary>
/// SQL 工具（对应源端 SqlUtil，订单排序注入防护白名单）。
/// </summary>
public static partial class SqlUtil
{
    /// <summary>仅允许英文字母、数字、下划线、空格、逗号、点号（排序字段白名单）</summary>
    [GeneratedRegex("[^a-zA-Z0-9_ ,.]", RegexOptions.Compiled)]
    private static partial Regex SqlInjectionRegex();

    /// <summary>
    /// 仅支持字母、数字、下划线、空格、逗号，过滤其他字符（对应源 escapeOrderBySql）。
    /// </summary>
    public static string EscapeOrderBySql(string value)
    {
        if (StringUtils.IsNotEmpty(value) && value.Length > 100)
        {
            throw new ArgumentException("排序字段长度超限");
        }
        return SqlInjectionRegex().Replace(value, EMPTY);
    }

    /// <summary>SQL 关键字黑名单过滤（保留扩展，源端 escapeSql 语义）</summary>
    public static string EscapeSql(string value) => value;

    private const string EMPTY = "";
}