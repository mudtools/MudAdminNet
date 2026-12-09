using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// OCR 字符框对齐（PRD-20 §4.3.5）：把整页识别文本按字符映射到 <see cref="OcrTextBox"/> 序列。
/// <para>
/// 识别引擎的整页文本由多行拼接而成，与逐字符框并非严格一一对应（空框、识别差异、
/// 行尾换行都会造成错位）。这里按“非空白字符顺序双指针”对齐：在后续有限窗口内寻找同字符框，
/// 命中则连同其间噪声框一起消费；窗口内找不到时该文本字符记 null 且不推进队列
/// （避免误吞后续仍可匹配的框），保证前缀单调不回退。
/// </para>
/// 用于把 chunk 起始字符换算成页内坐标，以及后续的原文高亮。
/// </summary>
internal static class OcrCharBoxMatcher
{
    /// <summary>按字符返回对齐框；<paramref name="text"/> 中的每个字符对应一个结果项（未对齐为 null）。</summary>
    public static IReadOnlyList<OcrTextBox?> MatchCharsToBoxes(string text, IReadOnlyList<OcrTextBox> boxes)
    {
        var result = new List<OcrTextBox?>(text.Length);
        if (string.IsNullOrEmpty(text) || boxes.Count == 0)
        {
            return result;
        }

        var candidates = new List<(char Char, OcrTextBox Box)>();
        foreach (var box in boxes)
        {
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                continue;
            }
            foreach (var ch in box.Text)
            {
                candidates.Add((ch, box));
            }
        }

        // 容错窗口：OCR 整页文本可能在个别字符上与框序列错位/缺字，向后看几个框找同字符即可；
        // 取太小会漏、太大会把不相干框绑定过来，5 是单行内的常见错位量级。
        const int WindowSize = 5;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                result.Add(null);
                continue;
            }

            var hit = -1;
            var limit = Math.Min(candidates.Count, WindowSize);
            for (var i = 0; i < limit; i++)
            {
                if (candidates[i].Char == ch)
                {
                    hit = i;
                    break;
                }
            }

            if (hit < 0)
            {
                // 队列不推进：后续字符仍可对齐原有框
                result.Add(null);
                continue;
            }

            result.Add(candidates[hit].Box);
            candidates.RemoveRange(0, hit + 1);
        }
        return result;
    }

    /// <summary>取首个非空白字符的对齐框；无法对齐或没有框时返回 null。</summary>
    public static OcrTextBox? FirstCharBox(string text, IReadOnlyList<OcrTextBox>? boxes)
    {
        if (string.IsNullOrEmpty(text) || boxes is null || boxes.Count == 0)
        {
            return null;
        }
        var start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start]))
        {
            start++;
        }
        return start >= text.Length ? null : MatchCharsToBoxes(text[start..], boxes).FirstOrDefault(box => box is not null);
    }
}
