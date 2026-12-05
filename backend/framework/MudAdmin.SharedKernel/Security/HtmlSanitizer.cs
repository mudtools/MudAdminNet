using System.Text.RegularExpressions;

namespace MudAdmin.SharedKernel.Security;

/// <summary>
/// HTML 清洗（对应源 EscapeUtil.clean + HTMLFilter）：
/// 语义是「剥离标签与危险协议」，而非转义引号——因此可以安全用于 JSON 字符串值，
/// 不会破坏报文结构（转义 <c>"</c> 会让 JSON 无法解析）。
/// 正则全部走 [GeneratedRegex]，编译期生成（docs/需求说明-01-系统基础设施.md）。
/// </summary>
public static partial class HtmlSanitizer
{
    /// <summary>危险标签（&lt;script&gt; / &lt;style&gt; / &lt;iframe&gt; …）：只剥离标签本身，保留内部文本，
    /// 与源端 HTMLFilter 语义一致（&lt;script&gt;alert(1)&lt;/script&gt; → alert(1)）</summary>
    [GeneratedRegex(@"<\s*/?\s*(script|style|iframe|object|embed|applet|template|link|meta|base)\b[^>]*>",
        RegexOptions.IgnoreCase)]
    private static partial Regex DangerousTagRegex();

    /// <summary>剩余普通标签（保留文本内容，剥离标签本身）</summary>
    [GeneratedRegex(@"<[^<>]*>", RegexOptions.Singleline)]
    private static partial Regex AnyTagRegex();

    /// <summary>javascript:/vbscript: 伪协议（只吃协议段本身，避免误伤普通文本）</summary>
    [GeneratedRegex(@"(?i)\b(?:javascript|vbscript)\s*:[^""'<>\s]*")]
    private static partial Regex ScriptSchemeRegex();

    /// <summary>data: 形式的可执行内容（仅命中 html/javascript 两类，不放宽到任意 data:）</summary>
    [GeneratedRegex(@"(?i)\bdata\s*:\s*(?:text/html|application/(?:javascript|ecmascript|xhtml\+xml))[^""'<>\s]*")]
    private static partial Regex DataSchemeRegex();

    /// <summary>控制字符（除常见空白）</summary>
    [GeneratedRegex(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F]")]
    private static partial Regex ControlCharRegex();

    /// <summary>
    /// 清洗文本：移除危险标签/协议与控制字符，保留可读文本。
    /// 幂等：对已清洗文本重复调用结果不变。
    /// </summary>
    public static string Clean(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        if (!IsDirty(value))
        {
            return value;
        }

        var result = DangerousTagRegex().Replace(value, string.Empty);
        result = AnyTagRegex().Replace(result, string.Empty);
        result = ScriptSchemeRegex().Replace(result, string.Empty);
        result = DataSchemeRegex().Replace(result, string.Empty);
        result = ControlCharRegex().Replace(result, string.Empty);
        return result;
    }

    /// <summary>是否包含需要清洗的内容（用于避免无谓的报文重写）</summary>
    public static bool IsDirty(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        return value.Contains('<', StringComparison.Ordinal)
               || ScriptSchemeRegex().IsMatch(value)
               || DataSchemeRegex().IsMatch(value)
               || ControlCharRegex().IsMatch(value);
    }
}
