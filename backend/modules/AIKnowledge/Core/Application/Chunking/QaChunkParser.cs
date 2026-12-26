using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>问答分块结果：块列表 + 无效行/续行统计（供调用方记日志与注记）。</summary>
internal sealed record QaChunkResult(IReadOnlyList<TextChunk> Chunks, int SkippedPairs, int MergedLines);

/// <summary>
/// qa 预设的纯规则解析：支持 TAB、逗号（CSV）与 Markdown 表格三种形态的问答文本，
/// 与文件名无关（docx/pdf 等抽取后的文本同样适用）。
/// <para>
/// 块正文 = "问题：{q}\t回答：{a}"（英文档 Question:/Answer:），其中模板进
/// <see cref="TextChunk.PrefixText"/>、正文区间仍指向原文答案切片，坐标契约与常规策略一致；
/// 真实问题写在 <see cref="TextChunk.Questions"/>（落既有 questions 列）。
/// 无分隔符行视为上一答案的续行，空问答对跳过并计数。
/// </para>
/// </summary>
internal static class QaChunkParser
{
    private static readonly string[] QuestionPrefixes =
        ["如何", "怎么", "为什么", "什么", "请问", "是否", "能否", "how", "what", "why", "when", "where", "who", "which", "can", "is", "are", "do", "does", "should"];

    /// <summary>
    /// 内容形态判定：能被解析出问答对、且多数非空行呈问答形态时才按 QA 成块；
    /// 文件名不参与判定（调用方仅用它做告警提示）。
    /// </summary>
    public static bool IsQaContent(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var lines = EnumerateLines(text);
        var delimiter = DetectDelimiter(text, lines);
        var parsed = Parse(text, lines, delimiter);
        if (parsed.Pairs.Count == 0 && delimiter != '\t')
        {
            parsed = Parse(text, lines, '\t');
        }

        if (parsed.Pairs.Count == 0)
        {
            return false;
        }

        var nonEmpty = 0;
        var shaped = 0;
        foreach (var (start, end) in lines)
        {
            var line = text.AsSpan(start, end - start).Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            nonEmpty++;
            shaped += LooksLikeQaLine(line) ? 1 : 0;
        }

        return shaped > 0 && shaped * 2 >= nonEmpty;
    }

    public static QaChunkResult Chunk(string text)
    {
        var lines = EnumerateLines(text);
        var delimiter = DetectDelimiter(text, lines);
        var parsed = Parse(text, lines, delimiter);
        if (parsed.Pairs.Count == 0 && delimiter != '\t')
        {
            // 解析失败回退 TAB：CSV 判定错误时仍尝试同文件里的 TAB 问答。
            parsed = Parse(text, lines, '\t');
        }

        if (parsed.Pairs.Count == 0)
        {
            throw new DomainException("文档未包含可解析的问答对（支持 TAB、逗号或 Markdown 表格）");
        }

        var chunks = parsed.Pairs
            .Select((pair, index) => BuildChunk(text, pair, index))
            .ToArray();
        return new QaChunkResult(chunks, parsed.Skipped, parsed.Merged);
    }

    private static TextChunk BuildChunk(string text, QaPair pair, int index)
    {
        var body = text[pair.AnswerStart..pair.AnswerEnd];
        var english = !ContainsCjk(pair.Question) && !ContainsCjk(body);
        var prefix = english
            ? $"Question: {pair.Question}\tAnswer: "
            : $"问题：{pair.Question}\t回答：";
        return new TextChunk
        {
            Text = prefix + body,
            PrefixText = prefix,
            ChunkIndex = index,
            StartPosition = pair.AnswerStart,
            EndPosition = pair.AnswerEnd,
            Questions = pair.Question
        };
    }

    private static char DetectDelimiter(string text, List<(int Start, int End)> lines)
    {
        var tabLines = 0;
        var twoValueCommaLines = 0;
        foreach (var (start, end) in lines)
        {
            var line = text.AsSpan(start, end - start).Trim();
            if (line.IsEmpty || IsMarkdownRow(line))
            {
                continue;
            }

            if (line.IndexOf('\t') >= 0)
            {
                tabLines++;
                continue;
            }

            var bar = line.IndexOf(',');
            if (bar > 0 && bar < line.Length - 1)
            {
                twoValueCommaLines++;
            }
        }

        // 全文无 TAB → 逗号；否则两值无 TAB 行占多数时用逗号，其余保持 TAB。
        return tabLines == 0 || twoValueCommaLines > tabLines ? ',' : '\t';
    }

    private static ParsedQa Parse(string text, List<(int Start, int End)> lines, char delimiter)
    {
        var pairs = new List<QaPair>();
        var skipped = 0;
        var merged = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            var (lineStart, lineEnd) = lines[index];
            var raw = text.AsSpan(lineStart, lineEnd - lineStart);
            var trimmed = raw.Trim();
            if (trimmed.IsEmpty)
            {
                continue;
            }

            var trimmedStart = lineStart + (raw.Length - raw.TrimStart().Length);
            var trimmedEnd = lineStart + raw.TrimEnd().Length;
            if (IsMarkdownRow(trimmed))
            {
                if (IsMarkdownSeparator(trimmed))
                {
                    continue;
                }

                // 表头行（下一行是分隔行）不参与问答。
                if (NextLineIsSeparator(text, lines, index))
                {
                    continue;
                }

                if (!TrySplitMarkdown(trimmed, trimmedStart, out var mdQuestion, out var mdAnswer,
                        out var mdAnswerStart, out var mdAnswerEnd))
                {
                    (skipped, merged) = MergeOrSkip(pairs, trimmedEnd, skipped, merged);
                    continue;
                }

                (skipped, merged) = Append(pairs, mdQuestion, mdAnswer, mdAnswerStart, mdAnswerEnd, trimmedEnd,
                    skipped, merged);
                continue;
            }

            if (!TrySplitDelimited(trimmed, trimmedStart, delimiter, out var question, out var answer,
                    out var answerStart, out var answerEnd))
            {
                (skipped, merged) = MergeOrSkip(pairs, trimmedEnd, skipped, merged);
                continue;
            }

            (skipped, merged) = Append(pairs, question, answer, answerStart, answerEnd, trimmedEnd, skipped,
                merged);
        }

        return new ParsedQa(pairs, skipped, merged);
    }

    private static (int Skipped, int Merged) Append(List<QaPair> pairs, string question, string answer,
        int answerStart, int answerEnd, int trimmedEnd, int skipped, int merged)
    {
        if (question.Length == 0 && answer.Length == 0)
        {
            return (skipped + 1, merged);
        }

        // 坏行并入上一答案（多行答案常见），无上一对时按空问答对跳过。
        if (question.Length == 0 || answer.Length == 0)
        {
            return MergeOrSkip(pairs, trimmedEnd, skipped, merged);
        }

        pairs.Add(new QaPair(question, answerStart, answerEnd));
        return (skipped, merged);
    }

    private static (int Skipped, int Merged) MergeOrSkip(List<QaPair> pairs, int continuationEnd, int skipped,
        int merged)
    {
        if (pairs.Count == 0)
        {
            return (skipped + 1, merged);
        }

        pairs[^1] = pairs[^1] with { AnswerEnd = Math.Max(pairs[^1].AnswerEnd, continuationEnd) };
        return (skipped, merged + 1);
    }

    private static bool TrySplitDelimited(ReadOnlySpan<char> line, int absoluteStart, char delimiter,
        out string question, out string answer, out int answerStart, out int answerEnd)
    {
        question = answer = string.Empty;
        answerStart = answerEnd = absoluteStart;
        var bar = line.IndexOf(delimiter);
        if (bar < 0)
        {
            return false;
        }

        var rawQuestion = line[..bar];
        var rawAnswer = line[(bar + 1)..];
        question = rawQuestion.Trim().ToString();
        answer = rawAnswer.Trim().ToString();
        answerStart = absoluteStart + bar + 1 + (rawAnswer.Length - rawAnswer.TrimStart().Length);
        answerEnd = absoluteStart + bar + 1 + rawAnswer.TrimEnd().Length;
        return true;
    }

    private static bool TrySplitMarkdown(ReadOnlySpan<char> line, int absoluteStart, out string question,
        out string answer, out int answerStart, out int answerEnd)
    {
        question = answer = string.Empty;
        answerStart = answerEnd = absoluteStart;
        var inner = line[1..^1];
        var bar = inner.IndexOf('|');
        // 只接受恰好两列（问题 | 答案），更多列视为坏行。
        if (bar < 0 || inner[(bar + 1)..].IndexOf('|') >= 0)
        {
            return false;
        }

        var rawQuestion = inner[..bar];
        var rawAnswer = inner[(bar + 1)..];
        question = rawQuestion.Trim().ToString();
        answer = rawAnswer.Trim().ToString();
        var answerRawStart = absoluteStart + 1 + bar + 1;
        answerStart = answerRawStart + (rawAnswer.Length - rawAnswer.TrimStart().Length);
        answerEnd = answerRawStart + rawAnswer.TrimEnd().Length;
        return true;
    }

    private static bool NextLineIsSeparator(string text, List<(int Start, int End)> lines, int index)
    {
        for (var next = index + 1; next < lines.Count; next++)
        {
            var (start, end) = lines[next];
            var line = text.AsSpan(start, end - start).Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            return IsMarkdownRow(line) && IsMarkdownSeparator(line);
        }

        return false;
    }

    private static bool IsMarkdownRow(ReadOnlySpan<char> line)
        => line.Length >= 2 && line[0] == '|' && line[^1] == '|';

    private static bool IsMarkdownSeparator(ReadOnlySpan<char> line)
    {
        var inner = line[1..^1];
        var cells = 0;
        foreach (var range in inner.Split('|'))
        {
            if (!IsSeparatorCell(inner[range]))
            {
                return false;
            }

            cells++;
        }

        return cells > 0;
    }

    private static bool IsSeparatorCell(ReadOnlySpan<char> cell)
    {
        var value = cell.Trim();
        var start = value.Length > 0 && value[0] == ':' ? 1 : 0;
        var end = value.Length > 0 && value[^1] == ':' ? value.Length - 1 : value.Length;
        if (end - start < 3)
        {
            return false;
        }

        for (var index = start; index < end; index++)
        {
            if (value[index] != '-')
            {
                return false;
            }
        }

        return true;
    }

    private static List<(int Start, int End)> EnumerateLines(string text)
    {
        var lines = new List<(int Start, int End)>();
        var start = 0;
        for (var index = 0; index <= text.Length; index++)
        {
            if (index != text.Length && text[index] != '\n')
            {
                continue;
            }

            var end = index;
            if (end > start && text[end - 1] == '\r')
            {
                end--;
            }

            lines.Add((start, end));
            start = index + 1;
        }

        return lines;
    }

    private static bool LooksLikeQaLine(ReadOnlySpan<char> line)
    {
        if (line.IsEmpty)
        {
            return false;
        }

        if (IsMarkdownRow(line))
        {
            return !IsMarkdownSeparator(line);
        }

        var tab = line.IndexOf('\t');
        if (tab > 0 && tab < line.Length - 1)
        {
            return !line[..tab].Trim().IsEmpty && !line[(tab + 1)..].Trim().IsEmpty;
        }

        var comma = line.IndexOf(',');
        if (comma <= 0 || comma >= line.Length - 1)
        {
            return false;
        }

        return !line[..comma].Trim().IsEmpty
            && !line[(comma + 1)..].Trim().IsEmpty
            && LooksLikeQuestion(line[..comma].Trim());
    }

    private static bool LooksLikeQuestion(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return false;
        }

        if (value[^1] is '?' or '？' || value.Length <= 10)
        {
            return true;
        }

        foreach (var prefix in QuestionPrefixes)
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsCjk(string value)
    {
        foreach (var ch in value)
        {
            if (ch is >= '\u4e00' and <= '\u9fff' or >= '\u3400' and <= '\u4dbf' or >= '\uf900' and <= '\ufaff')
            {
                return true;
            }
        }

        return false;
    }

    private sealed record QaPair(string Question, int AnswerStart, int AnswerEnd);

    private sealed record ParsedQa(List<QaPair> Pairs, int Skipped, int Merged);
}
