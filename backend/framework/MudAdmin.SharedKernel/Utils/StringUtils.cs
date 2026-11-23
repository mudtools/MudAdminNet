using System.Globalization;
using System.Text;

namespace MudAdmin.SharedKernel.Utils;

/// <summary>
/// 字符串工具（hutool StrUtil 精简替代，逐项对应源端调用清单）
/// </summary>
public static class StringUtils
{
    /// <summary>空字符串</summary>
    public const string Empty = "";

    /// <summary>下划线</summary>
    public const char Underline = '_';

    /// <summary>逗号分隔符</summary>
    public const string Separator = ",";

    /// <summary>是否空白</summary>
    public static bool IsBlank(string? str) => string.IsNullOrWhiteSpace(str);

    /// <summary>是否非空白</summary>
    public static bool IsNotBlank(string? str) => !string.IsNullOrWhiteSpace(str);

    /// <summary>是否为空（不 trim）</summary>
    public static bool IsEmpty(string? str) => string.IsNullOrEmpty(str);

    /// <summary>是否非空</summary>
    public static bool IsNotEmpty(string? str) => !string.IsNullOrEmpty(str);

    /// <summary>是否包含（忽略大小写可选）</summary>
    public static bool Contains(string? str, string searchStr, bool ignoreCase = true)
    {
        if (str is null || searchStr is null)
        {
            return false;
        }
        return str.Contains(searchStr, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>首字母大写；null/空返回空字符串</summary>
    public static string UpperFirst(string? str)
    {
        if (string.IsNullOrEmpty(str))
        {
            return Empty;
        }
        return char.ToUpperInvariant(str[0]) + str[1..];
    }

    /// <summary>首字母小写</summary>
    public static string LowerFirst(string str)
    {
        if (string.IsNullOrEmpty(str))
        {
            return str;
        }
        return char.ToLowerInvariant(str[0]) + str[1..];
    }

    /// <summary>
    /// 驼峰转下划线：userName → user_name。
    /// 连续大写按单词边界转换（同 hutool toUnderScoreCase / Jackson 蛇形语义）。
    /// </summary>
    public static string ToUnderScoreCase(string str)
    {
        ArgumentNullException.ThrowIfNull(str);
        var sb = new StringBuilder();
        for (var i = 0; i < str.Length; i++)
        {
            var c = str[i];
            var nextIsLower = i + 1 < str.Length && char.IsLower(str[i + 1]);
            var prevIsLower = i > 0 && char.IsLower(str[i - 1]);
            if (char.IsUpper(c) && (nextIsLower || prevIsLower))
            {
                sb.Append(Underline);
            }
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>截取子串</summary>
    public static string Sub(string? str, int fromIndex) => str is null ? Empty : str[Math.Min(fromIndex, str.Length)..];

    /// <summary>多对一替换（hutool replaceEach 语义）</summary>
    public static string ReplaceEach(string? text, string[] searchList, string[] replacementList)
    {
        if (text is null || searchList.Length == 0)
        {
            return text ?? Empty;
        }
        if (searchList.Length != replacementList.Length)
        {
            throw new ArgumentException("searchList 与 replacementList 长度必须一致");
        }
        var result = text;
        for (var i = 0; i < searchList.Length; i++)
        {
            result = result.Replace(searchList[i], replacementList[i], StringComparison.Ordinal);
        }
        return result;
    }

    /// <summary>去空白</summary>
    public static string Trim(string? str) => str?.Trim() ?? Empty;

    /// <summary>null 兜底</summary>
    public static string DefaultIfNull(string? str, string defaultVal = Empty) => str ?? defaultVal;

    /// <summary>是否为数字字符串</summary>
    public static bool IsNumeric(string? str) => long.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

    /// <summary>空字符串转 null</summary>
    public static string? EmptyToNull(string? str) => string.IsNullOrEmpty(str) ? null : str;
}