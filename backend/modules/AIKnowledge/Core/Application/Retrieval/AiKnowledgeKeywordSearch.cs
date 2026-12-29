using System.Text;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 关键词召回的分词与打分（混合检索的关键词通道）。
/// <para>
/// 仓储按数据库能力选择全文索引（SQLite FTS5 / PostgreSQL pg_trgm）或 LIKE 粗筛，
/// 本类负责查询词切分与内存打分，再交给 <see cref="AiVectorRrf"/> 与向量排名融合。
/// 中文按字符二元组切分，英文/数字按词切分；短查询（≤64 字符）额外保留完整短语以提高精确命中权重。
/// </para>
/// </summary>
public static class AiKnowledgeKeywordSearch
{
    /// <summary>命中来源：正文。</summary>
    public const string SourceContent = "keyword_content";

    /// <summary>命中来源：关键词字段。</summary>
    public const string SourceKeyword = "keyword_keyword";

    /// <summary>命中来源：问题字段。</summary>
    public const string SourceQuestion = "keyword_question";

    /// <summary>单次检索保留的最大检索词数（完整短语 + 二元组/英文词），读取方按此截断避免词表前后脱节。</summary>
    public const int MaxTokens = 12;
    private const int MaxFullTextTerms = 24;
    private const int MaxTokenLength = 32;

    /// <summary>从问题中提取检索词；无有效词（纯标点/空白）时返回空。</summary>
    /// <param name="normalizer">可选查询期归一/同义扩展器；传入后简繁字形先归一，命中的同义词随词项一起进入检索。</param>
    public static IReadOnlyList<string> Tokenize(string? question, AiKeywordQueryNormalizer? normalizer = null)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return [];
        }
        var text = normalizer?.Normalize(question) ?? question;
        text = text.Trim();
        if (text.Length > 500)
        {
            text = text[..500];
        }

        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string value)
        {
            if (value.Length is 0 or > MaxTokenLength || !seen.Add(value))
            {
                return;
            }
            if (tokens.Count >= MaxTokens)
            {
                return;
            }
            tokens.Add(value);
            if (normalizer is null)
            {
                return;
            }
            foreach (var synonym in normalizer.Expand(value))
            {
                if (tokens.Count >= MaxTokens || synonym.Length is 0 or > MaxTokenLength || !seen.Add(synonym))
                {
                    continue;
                }
                tokens.Add(synonym);
            }
        }

        if (text.Length is >= 2 and <= 64)
        {
            Add(text);
        }

        var latin = new StringBuilder();
        var cjk = new StringBuilder();
        foreach (var character in text)
        {
            if (IsCjk(character))
            {
                FlushLatin(latin, Add);
                cjk.Append(character);
                continue;
            }
            FlushCjk(cjk, Add);
            if (char.IsLetterOrDigit(character) && character < 128)
            {
                latin.Append(char.ToLowerInvariant(character));
            }
            else
            {
                FlushLatin(latin, Add);
            }
        }
        FlushLatin(latin, Add);
        FlushCjk(cjk, Add);
        return tokens;
    }

    /// <summary>
    /// 提取适合数据库全文索引的检索词：中文按三字窗口（trigram）、英文/数字按长度 ≥3 的词。
    /// 短于三字的查询返回空，由调用方回退 LIKE；SQLite FTS5 的 trigram 分词器与
    /// PostgreSQL 的 pg_trgm 都只对三字及以上片段有效。
    /// </summary>
    public static IReadOnlyList<string> FullTextTerms(string? question, AiKeywordQueryNormalizer? normalizer = null)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return [];
        }
        var text = normalizer?.Normalize(question) ?? question;
        text = text.Trim();
        if (text.Length > 500)
        {
            text = text[..500];
        }

        var terms = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string value)
        {
            if (value.Length is < 3 or > MaxTokenLength || !seen.Add(value))
            {
                return;
            }
            if (terms.Count >= MaxFullTextTerms)
            {
                return;
            }
            terms.Add(value);
            if (normalizer is null)
            {
                return;
            }
            foreach (var synonym in normalizer.Expand(value))
            {
                if (terms.Count >= MaxFullTextTerms || synonym.Length is < 3 or > MaxTokenLength || !seen.Add(synonym))
                {
                    continue;
                }
                terms.Add(synonym);
            }
        }

        var latin = new StringBuilder();
        var cjk = new StringBuilder();
        foreach (var character in text)
        {
            if (IsCjk(character))
            {
                FlushFullTextLatin(latin, Add);
                cjk.Append(character);
                continue;
            }
            FlushFullTextCjk(cjk, Add);
            if (char.IsLetterOrDigit(character) && character < 128)
            {
                latin.Append(char.ToLowerInvariant(character));
            }
            else
            {
                FlushFullTextLatin(latin, Add);
            }
        }
        FlushFullTextLatin(latin, Add);
        FlushFullTextCjk(cjk, Add);
        return terms;
    }

    /// <summary>
    /// 用检索词给候选分段打分：完整短语命中权重最高，词/二元组按出现次数累加。
    /// 正文权重恒为 1；<paramref name="keywords"/> 与 <paramref name="questions"/> 按
    /// <paramref name="keywordWeight"/> 参与（默认 0.8）。返回按分数降序、截断到
    /// <paramref name="limit"/> 的向量匹配（Score 归一化到 0..1），并标记贡献最大的字段来源。
    /// </summary>
    public static IReadOnlyList<AiVectorMatch> Rank(IReadOnlyList<AiKnowledgeKeywordChunk> candidates,
        IReadOnlyList<string> tokens, int limit, double keywordWeight = 0.8)
    {
        if (candidates.Count == 0 || tokens.Count == 0)
        {
            return [];
        }
        var phrase = tokens[0];
        var weight = Math.Clamp(keywordWeight, 0d, 1d);
        var scored = new List<(AiKnowledgeKeywordChunk Chunk, double Score, string Source)>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var contentScore = FieldScore(candidate.Content, phrase, tokens);
            var keywordScore = FieldScore(candidate.Keywords, phrase, tokens) * weight;
            var questionScore = FieldScore(candidate.Questions, phrase, tokens) * weight;
            var score = contentScore + keywordScore + questionScore;
            if (score <= 0)
            {
                continue;
            }
            var source = keywordScore > contentScore && keywordScore >= questionScore
                ? SourceKeyword
                : questionScore > contentScore && questionScore > keywordScore
                    ? SourceQuestion
                    : SourceContent;
            scored.Add((candidate, score, source));
        }
        if (scored.Count == 0)
        {
            return [];
        }
        var maximum = scored.Max(a => a.Score);
        // 上限由调用方按系统候选规模给出（精排上限可配到 MaxRetrievalCandidates），此处不再二次硬钳。
        return scored.OrderByDescending(a => a.Score).ThenBy(a => a.Chunk.ChunkId)
            .Take(Math.Max(1, limit))
            .Select(a => new AiVectorMatch($"keyword:{a.Chunk.ChunkId}", a.Chunk.KnowledgeId,
                a.Chunk.DocumentId, a.Chunk.ChunkId, a.Score / maximum, a.Source))
            .ToArray();
    }

    private static double FieldScore(string? field, string phrase, IReadOnlyList<string> tokens)
    {
        if (string.IsNullOrEmpty(field))
        {
            return 0d;
        }
        var score = CountOccurrences(field, phrase) * 3d;
        for (var index = 1; index < tokens.Count; index++)
        {
            score += CountOccurrences(field, tokens[index]);
        }
        return score;
    }

    private static int CountOccurrences(string content, string token)
    {
        if (token.Length == 0 || content.Length < token.Length)
        {
            return 0;
        }
        var count = 0;
        var start = 0;
        while (start <= content.Length - token.Length)
        {
            var index = content.IndexOf(token, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                break;
            }
            count++;
            start = index + token.Length;
        }
        return count;
    }

    private static void FlushLatin(StringBuilder buffer, Action<string> add)
    {
        if (buffer.Length >= 2)
        {
            add(buffer.ToString());
        }
        buffer.Clear();
    }

    private static void FlushCjk(StringBuilder buffer, Action<string> add)
    {
        if (buffer.Length == 1)
        {
            add(buffer.ToString());
        }
        else
        {
            for (var index = 0; index < buffer.Length - 1; index++)
            {
                add(buffer.ToString(index, 2));
            }
        }
        buffer.Clear();
    }

    private static void FlushFullTextLatin(StringBuilder buffer, Action<string> add)
    {
        if (buffer.Length >= 3)
        {
            add(buffer.ToString());
        }
        buffer.Clear();
    }

    private static void FlushFullTextCjk(StringBuilder buffer, Action<string> add)
    {
        for (var index = 0; index + 2 < buffer.Length; index++)
        {
            add(buffer.ToString(index, 3));
        }
        buffer.Clear();
    }

    private static bool IsCjk(char value)
        => value is >= '\u4E00' and <= '\u9FFF'
            or >= '\u3400' and <= '\u4DBF'
            or >= '\uF900' and <= '\uFAFF';
}
