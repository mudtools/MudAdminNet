namespace MudAdmin.Api.Contracts.Ai;

/// <summary>答案按句拆分后的片段：文本 + 起始下标 + 去掉尾部空白后的结束下标（改写插入点）。</summary>
public readonly record struct AiAnswerSentence(string Text, int Start, int ContentEnd);

/// <summary>
/// 答案分句唯一实现：句级归因与 Claim Filter 共用，避免两套标点口径产生漂移。
/// 代码围栏内的内容不拆句，避免把标记或改写插进代码块；中文标点恒为边界，
/// 英文标点仅在后续为空白或结尾时作为边界，换行恒为边界。
/// </summary>
public static class AiAnswerSentences
{
    /// <summary>拆分答案；空答案返回空列表。</summary>
    public static List<AiAnswerSentence> Split(string answer)
    {
        var sentences = new List<AiAnswerSentence>();
        var start = 0;
        var inFence = false;
        for (var index = 0; index < answer.Length; index++)
        {
            var ch = answer[index];
            if (ch is '`' && index + 2 < answer.Length && answer[index + 1] == '`' && answer[index + 2] == '`')
            {
                inFence = !inFence;
                index += 2;
                continue;
            }

            if (inFence)
            {
                continue;
            }

            var boundary = ch switch
            {
                '。' or '！' or '？' or '；' => true,
                '.' or '!' or '?' or ';' => index + 1 >= answer.Length || char.IsWhiteSpace(answer[index + 1]),
                '\n' => true,
                _ => false
            };
            if (!boundary)
            {
                continue;
            }

            var end = index + 1;
            sentences.Add(Build(answer, start, end));
            start = end;
        }

        if (start < answer.Length)
        {
            sentences.Add(Build(answer, start, answer.Length));
        }

        return sentences;
    }

    /// <summary>句子是否包含代码围栏或行内代码，此类句子不做挂接/改写。</summary>
    public static bool ContainsCode(AiAnswerSentence sentence) => sentence.Text.Contains('`');

    private static AiAnswerSentence Build(string answer, int start, int end)
    {
        var contentEnd = end;
        while (contentEnd > start && char.IsWhiteSpace(answer[contentEnd - 1]))
        {
            contentEnd--;
        }

        return new AiAnswerSentence(answer[start..contentEnd], start, contentEnd);
    }
}
