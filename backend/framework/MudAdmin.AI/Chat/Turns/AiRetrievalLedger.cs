using System.Security.Cryptography;
using System.Text;

using MudAdmin.Api.Contracts.AI;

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

/// <summary>账本登记结果：<see cref="IsNewContent"/> 标识下发正文是否为首次出现的实质内容（用于 seen 判定）。</summary>
public sealed record AiLedgerRegisterResult(AiRetrievalLedgerEntry Entry, bool IsNewContent);

/// <summary>
/// 单次尝试的检索账本：按分段与正文哈希去重、稳定编号、字符累计、已读标记、重复调用计数、墙钟与停滞检测。
/// 所有变更在锁内完成，保证模型并发工具调用下的线程安全。
/// </summary>
public sealed class AiRetrievalLedger
{
    /// <summary>命中摘要默认字符上限：足够模型判断是否精读，又不至于挤占上下文。</summary>
    public const int DefaultMaxSnippetChars = 600;

    /// <summary>账本内单条正文默认字符上限：精读由 <c>read_chunk</c> 承担完整正文。</summary>
    public const int DefaultMaxContentChars = 8_000;

    /// <summary>默认连续无新增命中停滞阈值。</summary>
    public const int DefaultStallThreshold = 2;

    private readonly object _gate = new();
    private readonly Dictionary<long, AiRetrievalLedgerEntry> _entries = new();
    private readonly HashSet<long> _readChunkIds = new();
    private readonly HashSet<string> _servedContentKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _sameCallCounts = new(StringComparer.Ordinal);
    private readonly TimeProvider? _timeProvider;
    private readonly int _stallThreshold;
    private int _nextIdNumber = 1;
    private int _servedCount;
    private int _consecutiveNoNewHitCalls;
    private long _searchStartedAtTimestamp;
    private bool _unreadHintServed;
    private bool _stallHintServed;

    public AiRetrievalLedger(TimeProvider? timeProvider = null, int stallThreshold = DefaultStallThreshold)
    {
        _timeProvider = timeProvider;
        _stallThreshold = Math.Max(1, stallThreshold);
    }

    /// <summary>本轮已累计入账的字符数（预算口径）。</summary>
    public int TotalChars { get; private set; }

    /// <summary>本轮检索调用次数（一轮 = 一次 search_knowledge；精读不计轮次）。</summary>
    public int SearchCallCount { get; private set; }

    /// <summary>本轮已向模型实际下发的新正文份数（按分段 + 正文哈希去重后的累计）。</summary>
    public int ServedCount
    {
        get
        {
            lock (_gate)
            {
                return _servedCount;
            }
        }
    }

    /// <summary>登记一次检索命中：同分段复用编号；同分段同正文哈希返回 IsNewContent=false。</summary>
    public AiLedgerRegisterResult Register(AiChatCitation citation, string snippet, string content,
        int maxSnippetChars = DefaultMaxSnippetChars, int maxContentChars = DefaultMaxContentChars)
    {
        var clampedContent = Clamp(content, maxContentChars);
        var contentKey = BuildContentKey(citation.ChunkId, content);
        lock (_gate)
        {
            var isNewContent = _servedContentKeys.Add(contentKey);
            if (isNewContent)
            {
                _servedCount++;
            }

            if (_entries.TryGetValue(citation.ChunkId, out var existing))
            {
                if (citation.Score <= existing.Score)
                {
                    return new AiLedgerRegisterResult(existing, isNewContent);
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
                    Content = clampedContent
                };
                _entries[citation.ChunkId] = updated;
                TotalChars += updated.Content.Length - existing.Content.Length;
                return new AiLedgerRegisterResult(updated, isNewContent);
            }

            var entry = new AiRetrievalLedgerEntry(_nextIdNumber++, citation.ChunkId, citation.DocumentId,
                citation.KnowledgeId, citation.KnowledgeName, citation.ChunkNo, citation.FileName,
                citation.DocumentCode, citation.Heading, citation.Score,
                Clamp(snippet, maxSnippetChars), clampedContent);
            _entries.Add(citation.ChunkId, entry);
            TotalChars += entry.Content.Length;
            return new AiLedgerRegisterResult(entry, true);
        }
    }

    /// <summary>登记一次精读命中：编号同样稳定；同正文哈希不重复计为新增下发。</summary>
    public AiLedgerRegisterResult RegisterRead(long chunkId, long documentId, long knowledgeId,
        string knowledgeName, int chunkNo, string fileName, string? documentCode, string? heading,
        string content, int maxContentChars = DefaultMaxContentChars)
    {
        var clamped = Clamp(content, maxContentChars);
        var contentKey = BuildContentKey(chunkId, content);
        lock (_gate)
        {
            var isNewContent = _servedContentKeys.Add(contentKey);
            if (isNewContent)
            {
                _servedCount++;
            }

            if (_entries.TryGetValue(chunkId, out var existing))
            {
                if (existing.Content.Length >= clamped.Length && !string.IsNullOrEmpty(existing.Content))
                {
                    return new AiLedgerRegisterResult(existing, isNewContent);
                }

                var updated = existing with
                {
                    Content = clamped,
                    Snippet = existing.Snippet.Length == 0 ? Clamp(clamped, DefaultMaxSnippetChars) : existing.Snippet
                };
                _entries[chunkId] = updated;
                TotalChars += updated.Content.Length - existing.Content.Length;
                return new AiLedgerRegisterResult(updated, isNewContent);
            }

            var entry = new AiRetrievalLedgerEntry(_nextIdNumber++, chunkId, documentId, knowledgeId,
                knowledgeName, chunkNo, fileName, documentCode, heading, 0d,
                Clamp(content, DefaultMaxSnippetChars), clamped);
            _entries.Add(chunkId, entry);
            TotalChars += entry.Content.Length;
            return new AiLedgerRegisterResult(entry, true);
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
    /// 重复调用护栏：同一 <paramref name="callKey"/>（应含工具名、intent 与归一化参数）
    /// 最多放行 <c>max(1, maxSameCall)</c> 次，下一次起拦截。
    /// </summary>
    public bool TryBeginSameCall(string callKey, int maxSameCall)
    {
        lock (_gate)
        {
            _sameCallCounts.TryGetValue(callKey, out var count);
            var allowed = Math.Max(1, maxSameCall);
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

    /// <summary>锚定墙钟起点：首次检索或定位调用开始时记录一次，供时间维度判定。</summary>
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

    /// <summary>未精读命中达到 <paramref name="minUnread"/> 条时消费一次「未读」提示（全程仅一次）。</summary>
    public bool TryConsumeUnreadHint(int minUnread = 3)
    {
        lock (_gate)
        {
            var unread = 0;
            foreach (var chunkId in _entries.Keys)
            {
                if (!_readChunkIds.Contains(chunkId))
                {
                    unread++;
                }
            }

            if (_unreadHintServed || unread < Math.Max(1, minUnread))
            {
                return false;
            }

            _unreadHintServed = true;
            return true;
        }
    }

    /// <summary>连续无新增命中达到配置阈值时消费一次「检索停滞」提示。</summary>
    public bool TryConsumeStallHint()
    {
        lock (_gate)
        {
            if (_stallHintServed || _consecutiveNoNewHitCalls < _stallThreshold)
            {
                return false;
            }

            _stallHintServed = true;
            return true;
        }
    }

    private static string BuildContentKey(long chunkId, string content)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content ?? string.Empty));
        var hex = Convert.ToHexString(bytes.AsSpan(0, 8)).ToLowerInvariant();
        return $"{chunkId}:{hex}";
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
