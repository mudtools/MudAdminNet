using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// PDF 文字层乱码检测（纯算法无模型依赖）。两类乱码：
/// ① 单字符不可映射（PUA / U+FFFD / 控制符 / Unicode Cn/Cs）或 pdfminer 的 <c>(cid:N)</c> 占位；
/// ② 子集字体编码损坏——文字层几乎全为 ASCII 标点、无 CJK 输出，但字符来自带子集前缀的字体。
/// 命中后由 <see cref="DocumentTextExtractor"/> 决定是否清空文字层并进入整页渲染 OCR；本地 OCR 不可用时保留原文字层并注记，避免"清了文字层又识别不出来"导致整页丢内容。
/// </summary>
public static partial class PdfGarbledTextDetector
{
    private static readonly Regex CidPattern = GetCidPattern();

    /// <summary>PDF 子集字体前缀，如 <c>DY1+ZLQDm1-1</c>。</summary>
    private static readonly Regex SubsetFontPattern = GetSubsetFontPattern();

    /// <summary>单个 Unicode 码位是否为乱码字符。</summary>
    public static bool IsGarbledChar(Rune rune)
    {
        var value = rune.Value;
        if (value is >= 0xE000 and <= 0xF8FF
            or >= 0xF0000 and <= 0xFFFFF
            or >= 0x100000 and <= 0x10FFFF
            or 0xFFFD)
        {
            return true;
        }
        if (value < 0x20 && value is not ('\t' or '\n' or '\r'))
        {
            return true;
        }
        if (value is >= 0x80 and <= 0x9F)
        {
            return true;
        }
        var category = Rune.GetUnicodeCategory(rune);
        return category is UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate;
    }

    /// <summary>
    /// 文本级乱码判定：命中 <c>(cid:N)</c> 直接判乱码；否则按非空白字符中乱码占比 ≥
    /// <paramref name="threshold"/> 判定。
    /// </summary>
    public static bool IsGarbledText(string? text, double threshold = 0.5)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        if (CidPattern.IsMatch(text))
        {
            return true;
        }

        var total = 0;
        var garbled = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                continue;
            }
            total++;
            if (IsGarbledChar(rune))
            {
                garbled++;
            }
        }
        return total > 0 && (double)garbled / total >= threshold;
    }

    /// <summary>
    /// 字体编码型乱码：非空白字符中带子集字体前缀的占比 ≥ 0.3，且 CJK 字符占比 &lt; 0.05、
    /// ASCII 标点占比 &gt; 0.4。
    /// </summary>
    public static bool IsGarbledByFontEncoding(IReadOnlyList<PdfTextGlyph> glyphs, int minChars = 20)
    {
        if (glyphs.Count < minChars)
        {
            return false;
        }

        var total = 0;
        var subset = 0;
        var cjk = 0;
        var asciiPunctuation = 0;
        foreach (var glyph in glyphs)
        {
            if (string.IsNullOrEmpty(glyph.Text) || string.IsNullOrWhiteSpace(glyph.Text))
            {
                continue;
            }
            total++;
            if (!string.IsNullOrEmpty(glyph.FontName) && SubsetFontPattern.IsMatch(glyph.FontName))
            {
                subset++;
            }

            var first = glyph.Text.EnumerateRunes().First();
            var value = first.Value;
            if (value is >= 0x2E80 and <= 0x9FFF
                or >= 0xF900 and <= 0xFAFF
                or >= 0x20000 and <= 0x2FA1F
                or >= 0xAC00 and <= 0xD7AF
                or >= 0x3040 and <= 0x30FF)
            {
                cjk++;
            }
            else if (value is >= 0x21 and <= 0x2F
                     or >= 0x3A and <= 0x40
                     or >= 0x5B and <= 0x60
                     or >= 0x7B and <= 0x7E)
            {
                asciiPunctuation++;
            }
        }

        if (total < minChars)
        {
            return false;
        }
        if ((double)subset / total < 0.3)
        {
            return false;
        }
        return (double)cjk / total < 0.05 && (double)asciiPunctuation / total > 0.4;
    }

    /// <summary>
    /// OCR 是否能表达该文字（字母表覆盖率语义）。
    /// <para>
    /// 本地引擎是 SimdPaddleOCR 的中文模型，字母表只覆盖 ASCII、中日韩统一表意文字、假名与中英文标点；
    /// 西里尔/希腊/谚文/带变音符拉丁等字符它识别不出来。覆盖率 &lt; <paramref name="minCoverage"/> 时返回 false，
    /// 由调用方保留原文字层，避免"清了文字层又 OCR 不出来"把整页丢成不可读。
    /// </para>
    /// </summary>
    public static bool CanOcrRepresent(string? text, double minCoverage = 0.8)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }
        var total = 0;
        var representable = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                continue;
            }
            total++;
            if (IsOcrRepresentable(rune))
            {
                representable++;
            }
        }
        return total == 0 || (double)representable / total >= minCoverage;
    }

    /// <summary>单个码位是否落在本地 OCR 模型的字母表内。</summary>
    private static bool IsOcrRepresentable(Rune rune)
    {
        var value = rune.Value;
        return value is >= 0x20 and <= 0x7E          // ASCII 可打印
            or >= 0x3000 and <= 0x303F                // CJK 符号与标点
            or >= 0x3040 and <= 0x30FF                // 平假名 / 片假名
            or >= 0x3400 and <= 0x4DBF                // CJK 扩展 A
            or >= 0x4E00 and <= 0x9FFF                // CJK 统一表意文字
            or >= 0xF900 and <= 0xFAFF                // CJK 兼容表意文字
            or >= 0xFF00 and <= 0xFFEF                // 全角形式
            or >= 0x20000 and <= 0x2FA1F;             // CJK 扩展 B~F
    }

    [GeneratedRegex(@"\(cid:\d+\)", RegexOptions.Compiled)]
    private static partial Regex GetCidPattern();
    [GeneratedRegex("^[A-Z0-9]{2,6}\\+", RegexOptions.Compiled)]
    private static partial Regex GetSubsetFontPattern();
}

/// <summary>PDF 单个字符及其字体名（供字体编码型乱码判定）。</summary>
public readonly record struct PdfTextGlyph(string Text, string? FontName);
