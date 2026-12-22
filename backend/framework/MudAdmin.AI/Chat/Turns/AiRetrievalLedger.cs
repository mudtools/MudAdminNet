using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 检索账本条目：一次命中对应一个稳定 <c>[ID:n]</c> 编号，按首次命中顺序分配，
/// 后续重复命中复用同一编号（去重保留首次登记的内容与最高分）。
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
/// 单次尝试的检索账本：多轮工具调用的命中收敛、字符累计、已读标记与重复调用计数。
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

    private readonly object _gate = new();
    private readonly Dictionary<long, AiRetrievalLedgerEntry> _entries = new();
    private readonly HashSet<long> _readChunkIds = new();
    private readonly Dictionary<string, int> _sameCallCounts = new(StringComparer.Ordinal);
    private int _nextIdNumber = 1;
    private bool _stallHintServed;

    /// <summary>本轮已累计入账的字符数（预算口径）。</summary>
    public int TotalChars { get; private set; }

    /// <summary>本轮检索调用次数（一轮 = 一次 search_knowledge；精读不计轮次）。</summary>
    public int SearchCallCount { get; private set; }

    /// <summary>登记一次检索命中：同 chunkId 只保留首次编号，分数取较高者。</summary>
    public AiRetrievalLedgerEntry Register(AiChatCitation citation, string snippet, string content,
        int maxSnippetChars = DefaultMaxSnippetChars, int maxContentChars = DefaultMaxContentChars)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(citation.ChunkId, out var existing))
            {
                return existing;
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

    /// <summary>登记一次精读命中：没有检索分数，编号同样稳定分配。</summary>
    public AiRetrievalLedgerEntry RegisterRead(long chunkId, long documentId, long knowledgeId,
        string knowledgeName, int chunkNo, string fileName, string? documentCode, string? heading,
        string content, int maxContentChars = DefaultMaxContentChars)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(chunkId, out var existing))
            {
                return existing;
            }
            var entry = new AiRetrievalLedgerEntry(_nextIdNumber++, chunkId, documentId, knowledgeId,
                knowledgeName, chunkNo, fileName, documentCode, heading, 0d,
                Clamp(content, DefaultMaxSnippetChars), Clamp(content, maxContentChars));
            _entries.Add(chunkId, entry);
            TotalChars += entry.Content.Length;
            return entry;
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
    /// <paramref name="maxSameCall"/> 次，超出返回 false（不执行，直接回提示信封）。
    /// </summary>
    public bool TryBeginSameCall(string callKey, int maxSameCall)
    {
        lock (_gate)
        {
            _sameCallCounts.TryGetValue(callKey, out var count);
            if (count >= Math.Max(1, maxSameCall))
            {
                return false;
            }
            _sameCallCounts[callKey] = count + 1;
            return true;
        }
    }

    /// <summary>记一次检索调用（轮次预算口径）。</summary>
    public void CompleteSearchCall()
    {
        lock (_gate)
        {
            SearchCallCount++;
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

    /// <summary>看门狗提示每轮最多消费一次，避免每帧重复刷屏。</summary>
    public bool TryConsumeStallHint()
    {
        lock (_gate)
        {
            var hasUnread = _entries.Keys.Any(chunkId => !_readChunkIds.Contains(chunkId));
            if (_stallHintServed || !hasUnread)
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
