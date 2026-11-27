using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application;

public static class AiKnowledgeTextChunker
{
    public static IReadOnlyList<string> Split(string text, int targetChars, int overlapChars)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }
        if (targetChars < 100 || overlapChars < 0 || overlapChars >= targetChars)
        {
            throw new InvalidOperationException("知识分段长度配置无效");
        }
        var normalized = text.Replace("\r\n", "\n").Trim();
        var chunks = new List<string>();
        var start = 0;
        while (start < normalized.Length)
        {
            var end = Math.Min(start + targetChars, normalized.Length);
            if (end < normalized.Length)
            {
                var searchFrom = start + targetChars / 2;
                var separator = normalized.LastIndexOfAny(['\n', '。', '！', '？', '；', ';'], end - 1, end - searchFrom);
                if (separator >= searchFrom)
                {
                    end = separator + 1;
                }
            }
            var chunk = normalized[start..end].Trim();
            if (chunk.Length > 0)
            {
                chunks.Add(chunk);
            }
            if (end == normalized.Length)
            {
                break;
            }
            start = Math.Max(start + 1, end - overlapChars);
        }
        return chunks;
    }

    public static int EstimateTokens(string text)
        => Math.Max(1, text.Count(char.IsAsciiLetterOrDigit) / 4 + text.Count(c => !char.IsAsciiLetterOrDigit(c)));
}
