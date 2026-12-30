using System.Globalization;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 回答期引用审计（只读）：在掩码与引用绑定之后，对最终回答中的每个 <c>[k]</c> 回源 Chunk 正文，
/// 按归一化口径（折叠空白、统一全半角标点/大小写）判断引用附近支撑句能否在源文本定位。
/// <para>
/// 判据为「归一化原文包含支撑句」或「词项覆盖率 ≥ <see cref="AiRagCitationAuditOptions.MinSnippetOverlap"/>」，
/// 双判据皆不命中才记 <c>unverified</c>；实现绝不重写 <c>[k]</c>、不修改绑定集合、不删除引用条目。
/// 全过程零模型调用，仅一次分段正文批量查询与纯文本比对。
/// </para>
/// </summary>
public sealed partial class AiCitationAudit(
    IFreeSql fsql,
    IOptionsMonitor<AiOptions> options,
    ILogger<AiCitationAudit> logger) : IAiCitationAudit
{
    /// <summary>句子边界（含换行）：用于截取引用所在的支撑句。</summary>
    private static readonly char[] SentenceBoundaries = ['。', '！', '？', '；', '\n', '!', '?', ';'];

    /// <summary>子句边界：句子过大时退化为引用附近子句，提升改写场景下的可定位率。</summary>
    private static readonly char[] ClauseBoundaries = ['，', '、', ',', '；', ';'];

    public async Task<AiCitationAuditResult> AuditAsync(string answer, IReadOnlyList<AiChatCitation> citations,
        string mode, CancellationToken ct = default)
    {
        var normalizedMode = AiCitationAuditModes.Normalize(mode);
        if (citations.Count == 0 || string.IsNullOrWhiteSpace(answer))
        {
            return new AiCitationAuditResult([],
                new AiCitationAuditSummary(0, 0, 0, normalizedMode));
        }

        var contents = await LoadChunkContentsAsync(citations, ct).ConfigureAwait(false);
        var threshold = Math.Clamp(options.CurrentValue.Rag.CitationAudit.MinSnippetOverlap, 0d, 1d);
        var items = new AiCitationAuditItem[citations.Count];
        for (var index = 0; index < citations.Count; index++)
        {
            var citation = citations[index];
            var verified = contents.TryGetValue(citation.ChunkId, out var content)
                           && !string.IsNullOrWhiteSpace(content)
                           && HasSupportedSnippet(answer, index + 1, content, threshold);
            items[index] = new AiCitationAuditItem(index + 1, verified);
        }

        var verifiedCount = items.Count(static item => item.Verified);
        var summary = new AiCitationAuditSummary(citations.Count, verifiedCount,
            citations.Count - verifiedCount, normalizedMode);
        AiChatMetrics.OnCitationAudit(new AiCitationAuditResult(items, summary), normalizedMode);
        Log.LogAuditCompleted(logger, summary.Total, summary.Verified, normalizedMode);
        return new AiCitationAuditResult(items, summary);
    }

    /// <summary>批量读取绑定源 Chunk 正文：只取 <see cref="AiKnowledgeChunk.Content"/>，不读向量与媒体等重字段。</summary>
    private async Task<IReadOnlyDictionary<long, string>> LoadChunkContentsAsync(
        IReadOnlyList<AiChatCitation> citations, CancellationToken ct)
    {
        var chunkIds = citations.Select(static citation => citation.ChunkId).Distinct().ToArray();
        if (chunkIds.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<AiKnowledgeChunk>()
            .Where(chunk => chunkIds.Contains(chunk.Id))
            .ToListAsync(chunk => new { chunk.Id, chunk.Content }, ct)
            .ConfigureAwait(false);
        return rows.ToDictionary(static row => row.Id, static row => row.Content);
    }

    /// <summary>引用附近支撑句是否存在可在源文本定位的候选：整句或子句任一命中即视为已核实。</summary>
    private static bool HasSupportedSnippet(string answer, int citationNumber, string source, double threshold)
    {
        var normalizedSource = Normalize(source);
        foreach (var (start, length, markerLength) in EnumerateMarkers(answer))
        {
            if (int.Parse(answer.AsSpan(start + 1, markerLength - 2),
                    CultureInfo.InvariantCulture) != citationNumber)
            {
                continue;
            }

            var sentenceStart = LastIndexBefore(answer, SentenceBoundaries, start);
            var sentenceEnd = IndexAfter(answer, SentenceBoundaries, start + markerLength);
            var candidates = new List<string>(2)
            {
                answer[sentenceStart..sentenceEnd]
            };

            // 子句兜底：模型常把引用挂在长句末，整句改写后原文包含失败但子句仍可定位。
            var clauseStart = LastIndexBefore(answer, ClauseBoundaries, start);
            var clauseEnd = IndexAfter(answer, ClauseBoundaries, start + markerLength);
            if (clauseStart > sentenceStart || clauseEnd < sentenceEnd)
            {
                candidates.Add(answer[clauseStart..clauseEnd]);
            }

            foreach (var candidate in candidates)
            {
                if (IsLocatable(candidate, normalizedSource, threshold))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>归一化后原文包含支撑句，或支撑词项覆盖率不低于阈值，二者任一命中即定位成功。</summary>
    private static bool IsLocatable(string snippet, string normalizedSource, double threshold)
    {
        var normalized = Normalize(snippet);
        if (normalized.Length == 0 || !ContainsLetterOrDigit(normalized))
        {
            return false;
        }

        if (normalizedSource.Contains(normalized, StringComparison.Ordinal))
        {
            return true;
        }

        var tokens = Tokenize(normalized);
        if (tokens.Count == 0)
        {
            return false;
        }

        var sourceTokens = new HashSet<string>(Tokenize(normalizedSource), StringComparer.Ordinal);
        var hits = tokens.Count(token => sourceTokens.Contains(token));
        return hits / (double)tokens.Count >= threshold;
    }

    /// <summary>
    /// 文本归一化：Compatibility Form KC 统一全半角字符，显式映射中文标点为 ASCII，
    /// 再折叠连续空白并逐字符小写；只服务于比对，不产出任何面向用户或日志的正文。
    /// </summary>
    private static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var previousSpace = false;
        foreach (var character in text.Normalize(System.Text.NormalizationForm.FormKC))
        {
            var current = MapPunctuation(character);
            if (current == ' ')
            {
                if (!previousSpace)
                {
                    builder.Append(' ');
                    previousSpace = true;
                }

                continue;
            }

            builder.Append(char.ToLowerInvariant(current));
            previousSpace = false;
        }

        return builder.ToString().Trim();
    }

    private static char MapPunctuation(char character) => character switch
    {
        '。' or '．' => '.',
        '，' or '、' => ',',
        '！' => '!',
        '？' => '?',
        '；' => ';',
        '：' => ':',
        '（' => '(',
        '）' => ')',
        '【' or '「' or '『' => '[',
        '】' or '」' or '』' => ']',
        '“' or '”' => '"',
        '‘' or '’' => '\'',
        '—' or '–' => '-',
        '…' => '.',
        '～' => '~',
        _ => character
    };

    /// <summary>词项切分：拉丁字母/数字连续成词，CJK 按字切分，其余标点与空白丢弃。</summary>
    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var character in text)
        {
            if (IsCjk(character))
            {
                Flush(current, tokens);
                tokens.Add(character.ToString());
            }
            else if (char.IsLetterOrDigit(character))
            {
                current.Append(character);
            }
            else
            {
                Flush(current, tokens);
            }
        }

        Flush(current, tokens);
        return tokens;
    }

    private static void Flush(StringBuilder builder, List<string> tokens)
    {
        if (builder.Length > 0)
        {
            tokens.Add(builder.ToString());
            builder.Clear();
        }
    }

    private static bool ContainsLetterOrDigit(string text)
    {
        foreach (var character in text)
        {
            if (char.IsLetterOrDigit(character))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCjk(char character)
        => character is >= '\u4e00' and <= '\u9fff'
           or >= '\u3400' and <= '\u4dbf'
           or >= '\u3040' and <= '\u30ff';

    /// <summary>枚举答案中的 <c>[k]</c> 标记，返回起始下标与整段长度。</summary>
    private static IEnumerable<(int Start, int Length, int MarkerLength)> EnumerateMarkers(string answer)
    {
        var offset = 0;
        while (true)
        {
            var start = answer.IndexOf('[', offset);
            if (start < 0)
            {
                yield break;
            }

            var end = start + 1;
            while (end < answer.Length && char.IsAsciiDigit(answer[end]))
            {
                end++;
            }

            if (end < answer.Length && answer[end] == ']' && end > start + 1)
            {
                yield return (start, end - start + 1, end - start + 1);
            }

            offset = end > start + 1 ? end : start + 1;
        }
    }

    private static int LastIndexBefore(string text, char[] boundaries, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (Array.IndexOf(boundaries, text[i]) >= 0)
            {
                return i + 1;
            }
        }

        return 0;
    }

    private static int IndexAfter(string text, char[] boundaries, int index)
    {
        for (var i = index; i < text.Length; i++)
        {
            if (Array.IndexOf(boundaries, text[i]) >= 0)
            {
                return i + 1;
            }
        }

        return text.Length;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "引用审计完成：总计 {Total} 条，已核实 {Verified} 条，档位 {Mode}")]
        public static partial void LogAuditCompleted(ILogger logger, int total, int verified, string mode);
    }
}
