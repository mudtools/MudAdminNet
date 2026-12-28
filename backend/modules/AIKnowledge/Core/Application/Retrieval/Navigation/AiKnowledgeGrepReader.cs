using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;

/// <summary>
/// 全库正则/关键词定位：单库、可见范围内扫描已就绪文档的可见非空分段。
/// 只读、不进检索账本；正则长度、超时与扫描规模均有硬护栏，超限返回 <c>blocked</c> 而非抛错。
/// </summary>
public sealed partial class AiKnowledgeGrepReader(
    IAiKnowledgeProbeStore probeStore,
    IAiKnowledgeAccessGuard accessGuard,
    ILogger<AiKnowledgeGrepReader> logger) : IAiKnowledgeGrepReader
{
    /// <summary>正则模式最大长度。</summary>
    private const int MaxRegexLength = 256;

    /// <summary>关键词模式最大长度。</summary>
    private const int MaxKeywordLength = 200;

    /// <summary>单次返回命中条数上限。</summary>
    private const int MaxHits = 50;

    /// <summary>单次扫描正文块数上限（防全库拖拽）。</summary>
    private const int MaxScanChunks = 3_000;

    /// <summary>命中摘要窗口半径。</summary>
    private const int SnippetRadius = 80;

    /// <summary>正则单次匹配超时：防灾难性回溯拖垮线程池。</summary>
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    private const string StatusOk = "ok";
    private const string StatusBlocked = "blocked";

    /// <summary>定位器：把一处正文的所有命中区间写入 <paramref name="matches"/>（起点含、终点不含）。</summary>
    private delegate void Matcher(string content, List<(int Start, int End)> matches);

    public async Task<AiKnowledgeGrepResult> GrepAsync(AiKnowledgeGrepQuery query, CancellationToken ct = default)
    {
        if (query.KnowledgeId <= 0 || string.IsNullOrWhiteSpace(query.Pattern))
        {
            return Blocked("知识库或定位模式无效");
        }

        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.ReadBit, ct);
        var limit = Math.Clamp(query.Limit, 1, MaxHits);
        var pattern = query.Pattern.Trim();
        Matcher matcher;
        try
        {
            matcher = query.IsRegex ? CreateRegexMatcher(pattern) : CreateKeywordMatcher(pattern);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException && query.IsRegex)
        {
            Log.LogGrepPatternRejected(logger, query.KnowledgeId, exception.Message);
            return Blocked("正则模式无法编译或含线性引擎不支持的语法，请改用更简单的表达式",
                AiKnowledgeGrepErrorCodes.RegexUnsupported);
        }
        catch (ArgumentException exception)
        {
            Log.LogGrepPatternRejected(logger, query.KnowledgeId, exception.Message);
            return Blocked(exception.Message,
                query.IsRegex ? AiKnowledgeGrepErrorCodes.RegexUnsupported : null);
        }

        var chunks = await probeStore.ListVisibleChunkScansAsync(query.KnowledgeId, MaxScanChunks, ct);
        var hits = new List<AiKnowledgeGrepHit>(Math.Min(limit, 16));
        var positions = new List<(int Start, int End)>(4);
        foreach (var chunk in chunks)
        {
            if (hits.Count >= limit)
            {
                break;
            }
            try
            {
                positions.Clear();
                matcher(chunk.Content, positions);
                foreach (var (start, end) in positions)
                {
                    if (hits.Count >= limit)
                    {
                        break;
                    }
                    hits.Add(new AiKnowledgeGrepHit(chunk.ChunkId, chunk.DocumentId, query.KnowledgeId,
                        chunk.FileName, chunk.DocumentCode, chunk.ChunkNo, chunk.Heading,
                        start, end, Snippet(chunk.Content, start, end)));
                }
            }
            catch (RegexMatchTimeoutException exception)
            {
                Log.LogGrepTimeout(logger, query.KnowledgeId, chunk.ChunkId, exception.MatchTimeout);
                return Blocked("正则匹配超时，请收窄模式或缩小范围", AiKnowledgeGrepErrorCodes.RegexBlocked);
            }
        }

        AiKnowledgeMetrics.OnNavigateCall(AiRetrievalToolNames.GrepChunks, StatusOk);
        var message = hits.Count >= limit ? $"命中较多，仅返回前 {limit} 条" : null;
        return new AiKnowledgeGrepResult(true, StatusOk, message, hits, chunks.Count);
    }

    private static Matcher CreateRegexMatcher(string pattern)
    {
        if (pattern.Length > MaxRegexLength)
        {
            throw new ArgumentException($"正则长度超过 {MaxRegexLength}", nameof(pattern));
        }
        // 非回溯线性引擎拒绝环视与反向引用（抛 NotSupportedException），从构造上杜绝灾难性回溯。
        var regex = new Regex(pattern,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, MatchTimeout);
        return (content, matches) =>
        {
            foreach (System.Text.RegularExpressions.Match match in regex.Matches(content))
            {
                matches.Add((match.Index, match.Index + match.Length));
            }
        };
    }

    private static Matcher CreateKeywordMatcher(string pattern)
    {
        if (pattern.Length > MaxKeywordLength)
        {
            throw new ArgumentException($"关键词长度超过 {MaxKeywordLength}", nameof(pattern));
        }
        return (content, matches) =>
        {
            var index = content.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            while (index >= 0)
            {
                matches.Add((index, index + pattern.Length));
                index = content.IndexOf(pattern, index + pattern.Length, StringComparison.OrdinalIgnoreCase);
            }
        };
    }

    private static string Snippet(string content, int start, int end)
    {
        var from = Math.Max(0, start - SnippetRadius);
        var to = Math.Min(content.Length, end + SnippetRadius);
        var prefix = from > 0 ? "…" : "";
        var suffix = to < content.Length ? "…" : "";
        return prefix + content[from..to] + suffix;
    }

    private static AiKnowledgeGrepResult Blocked(string message, string? errorCode = null)
        => new(false, StatusBlocked, message, [], 0, errorCode);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "定位正则被拒绝：knowledgeId={KnowledgeId}, reason={Reason}")]
        public static partial void LogGrepPatternRejected(ILogger logger, long knowledgeId, string reason);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "定位正则匹配超时：knowledgeId={KnowledgeId}, chunkId={ChunkId}, timeout={Timeout}")]
        public static partial void LogGrepTimeout(ILogger logger, long knowledgeId, long chunkId, TimeSpan timeout);
    }
}
