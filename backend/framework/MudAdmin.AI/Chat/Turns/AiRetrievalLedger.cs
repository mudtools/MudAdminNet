using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 检索账本条目：一次命中对应一个稳定 <c>[ID:n]</c> 编号，按首次命中顺序分配，
/// 后续重复命中复用同一编号（编号不变、正文与分数取较高者）。
/// </summary>
public sealed record AiRetrievalLedgerEntry(
    int IdNumber,
    long ChunkId,
    long DocumentId,
    long KnowledgeId,
    string KnowledgeName,
    int ChunkNo,
    string FileName,
    string? DocumentCode,
    string? Heading,
    double Score,
    string Snippet,
    string Content);

/// <summary>
/// 单次尝试的检索账本：多轮工具调用的命中收敛、字符累计、已读标记、重复调用计数、墙钟与停滞检测。
/// <para>
/// 工具在模型驱动的多轮循环中可能被并发调用，所有变更必须线程安全；
/// 编号为 1 基且只在首次登记时分配，保证引用绑定阶段看到的顺序稳定。
/// </para>
/// </summary>
public sealed class AiRetrievalLedger
{
    /// <summary>命中摘要默认字符上限：足够模型判断是否精读，又不至于挤占上下文。</summary>
    public const int DefaultMaxSnippetChars = 600;

    /// <summary>账本内单条正文默认字符上限：精读由 <c>read_chunk</c> 承担完整正文。</summary>
    public const int DefaultMaxContentChars = 8_000;

    /// <summary>连续「无任何新增命中」达到该次数即判定检索停滞并提示一次。</summary>
    public const int StallThreshold = 2;

    private readonly object _gate = new();
    private readonly Dictionary<long, AiRetrievalLedgerEntry> _entries = new();
    private readonly HashSet<long> _readChunkIds = new();
    private readonly Dictionary<string, int> _sameCallCounts = new(StringComparer.Ordinal);
    private readonly TimeProvider? _timeProvider;
    private int _nextIdNumber = 1;
    private int _consecutiveNoNewHitCalls;
    private long _searchStartedAtTimestamp;
    private bool _unreadHintServed;
    private bool _stallHintServed;

    public AiRetrievalLedger(TimeProvider? timeProvider = null) => _timeProvider = timeProvider;

    /// <summary>本轮已累计入账的字符数（预算口径）。</summary>
    public int TotalChars { get; private set; }

    /// <summary>本轮检索调用次数（一轮 = 一次 search_knowledge；精读不计轮次）。</summary>
    public int SearchCallCount { get; private set; }

    /// <summary>
    /// 登记一次检索命中：同 chunkId 复用编号，分数取较高者并同步刷新其正文。
    /// </summary>
    public AiRetrievalLedgerEntry Register(AiChatCitation citation, string snippet, string content,
        int maxSnippetChars = DefaultMaxSnippetChars, int maxContentChars = DefaultMaxContentChars)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(citation.ChunkId, out var existing))
            {
                if (citation.Score <= existing.Score)
                {
                    return existing;
                }
                var updated = existing with
                {
                    DocumentId = citation.DocumentId,
                    KnowledgeId = citation.KnowledgeId,
                    KnowledgeName = citation.KnowledgeName,
                    ChunkNo = citation.ChunkNo,
                    FileName = citation.FileName,
                    DocumentCode = citation.DocumentCode,
                    Heading = citation.Heading,
                    Score = citation.Score,
                    Snippet = Clamp(snippet, maxSnippetChars),
                    Content = Clamp(content, maxContentChars)
                };
                _entries[citation.ChunkId] = updated;
                TotalChars += updated.Content.Length - existing.Content.Length;
                return updated;
            }

            var entry = new AiRetrievalLedgerEntry(_nextIdNumber++, citation.ChunkId, citation.DocumentId,
                citation.KnowledgeId, citation.KnowledgeName, citation.ChunkNo, citation.FileName,
                citation.DocumentCode, citation.Heading, citation.Score,
                Clamp(snippet, maxSnippetChars), Clamp(content, maxContentChars));
            _entries.Add(citation.ChunkId, entry);
            TotalChars += entry.Content.Length;
            return entry;
        }
    }

    /// <summary>
    /// 登记一次精读命中：没有检索分数，编号同样稳定分配；已登记分段仅在正文更长时补全正文。
    /// </summary>
    public AiRetrievalLedgerEntry RegisterRead(long chunkId, long documentId, long knowledgeId,
        string knowledgeName, int chunkNo, string fileName, string? documentCode, string? heading,
        string content, int maxContentChars = DefaultMaxContentChars)
    {
        lock (_gate)
        {
            var clamped = Clamp(content, maxContentChars);
            if (_entries.TryGetValue(chunkId, out var existing))
            {
                if (existing.Content.Length >= clamped.Length)
                {
                    return existing;
                }
                // 空片段（如导航证据只有标题）在精读补全正文时一并填补，避免引用预览长期为空。
                var updated = existing with
                {
                    Content = clamped,
                    Snippet = existing.Snippet.Length == 0 ? Clamp(clamped, DefaultMaxSnippetChars) : existing.Snippet
                };
                _entries[chunkId] = updated;
                TotalChars += updated.Content.Length - existing.Content.Length;
                return updated;
            }

            var entry = new AiRetrievalLedgerEntry(_nextIdNumber++, chunkId, documentId, knowledgeId,
                knowledgeName, chunkNo, fileName, documentCode, heading, 0d,
                Clamp(content, DefaultMaxSnippetChars), clamped);
            _entries.Add(chunkId, entry);
            TotalChars += entry.Content.Length;
            return entry;
        }
    }

    /// <summary>该分段是否已在账本中（用于统计「新增命中」）。</summary>
    public bool HasChunk(long chunkId)
    {
        lock (_gate)
        {
            return _entries.ContainsKey(chunkId);
        }
    }

    /// <summary>标记分段已被精读；返回是否为首次标记。</summary>
    public bool MarkRead(long chunkId)
    {
        lock (_gate)
        {
            return _entries.ContainsKey(chunkId) && _readChunkIds.Add(chunkId);
        }
    }

    /// <summary>
    /// 重复调用护栏：同一 <paramref name="callKey"/>（工具名 + 归一化参数）最多执行
    /// <c>maxSameCall - 1</c> 次——第 <paramref name="maxSameCall"/> 次起被拦截（不执行，直接回提示信封）。
    /// </summary>
    public bool TryBeginSameCall(string callKey, int maxSameCall)
    {
        lock (_gate)
        {
            _sameCallCounts.TryGetValue(callKey, out var count);
            // 语义为「第 N 次拦截」：N=2 时第 1 次放行、第 2 次拦截
            var allowed = Math.Max(0, maxSameCall - 1);
            if (count >= allowed)
            {
                return false;
            }
            _sameCallCounts[callKey] = count + 1;
            return true;
        }
    }

    /// <summary>记一次检索调用（轮次预算口径），并按是否有新增命中推进停滞检测。</summary>
    public void CompleteSearchCall(bool hasNewHits)
    {
        lock (_gate)
        {
            SearchCallCount++;
            _consecutiveNoNewHitCalls = hasNewHits ? 0 : _consecutiveNoNewHitCalls + 1;
        }
    }

    /// <summary>
    /// 锚定墙钟起点：首次检索调用开始时记录一次，供三维预算中的时间维度判定。
    /// </summary>
    public void MarkSearchStarted()
    {
        if (_timeProvider is null)
        {
            return;
        }
        lock (_gate)
        {
            if (_searchStartedAtTimestamp == 0)
            {
                _searchStartedAtTimestamp = _timeProvider.GetTimestamp();
            }
        }
    }

    /// <summary>墙钟是否已达上限：未注入时间源或尚未开始检索时一律视为未超。</summary>
    public bool IsWallClockExceeded(TimeSpan maxWallClock)
    {
        if (_timeProvider is null || maxWallClock <= TimeSpan.Zero)
        {
            return false;
        }
        lock (_gate)
        {
            return _searchStartedAtTimestamp != 0
                && _timeProvider.GetElapsedTime(_searchStartedAtTimestamp) >= maxWallClock;
        }
    }

    /// <summary>按 <c>[ID:n]</c> 编号升序的快照（引用绑定与信封输出共用）。</summary>
    public IReadOnlyList<AiRetrievalLedgerEntry> Snapshot()
    {
        lock (_gate)
        {
            return _entries.Values.OrderBy(entry => entry.IdNumber).ToArray();
        }
    }

    /// <summary>尚未被精读的命中所在文件名（用于看门狗提示「还有未读片段」）。</summary>
    public IReadOnlyList<string> UnreadFileNames()
    {
        lock (_gate)
        {
            return _entries.Values
                .Where(entry => !_readChunkIds.Contains(entry.ChunkId))
                .Select(entry => entry.FileName)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }
    }

    /// <summary>存在未精读命中时消费一次「未读」提示，避免每帧重复刷屏。</summary>
    public bool TryConsumeUnreadHint()
    {
        lock (_gate)
        {
            var hasUnread = _entries.Keys.Any(chunkId => !_readChunkIds.Contains(chunkId));
            if (_unreadHintServed || !hasUnread)
            {
                return false;
            }
            _unreadHintServed = true;
            return true;
        }
    }

    /// <summary>连续无新增命中达到阈值时消费一次「检索停滞」提示。</summary>
    public bool TryConsumeStallHint()
    {
        lock (_gate)
        {
            if (_stallHintServed || _consecutiveNoNewHitCalls < StallThreshold)
            {
                return false;
            }
            _stallHintServed = true;
            return true;
        }
    }

    private static string Clamp(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value ?? string.Empty;
        }
        var limit = Math.Max(1, maxLength);
        return string.Concat(value.AsSpan(0, limit), "…");
    }
}
