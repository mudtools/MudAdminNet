using System.Collections.Concurrent;

namespace MudAdmin.Ai.Governance;

/// <summary>
/// 槽位正文的进程内短缓存（docs/需求说明-05-AI.md §5.1.2）：
/// <para>
/// TTL 固定 60 秒，<b>命中/未命中都缓存</b>——缓存「缺失」同样重要，否则每次对话都要为 4 个槽位各查一次库。
/// 「保存后 ≤60 秒生效」这个口径就写在这里，不额外引入可配置 TTL（避免多一个可漂移的旋钮）。
/// </para>
/// </summary>
/// <remarks>
/// 用独立字典而非全局 <c>IMemoryCache</c>：后者的容量与计价策略由部署统一管理，
/// 组件内自持容器可保证「槽位缓存不参与全局淘汰策略」，也不影响其它缓存消费者。
/// </remarks>
public sealed class AiPromptSlotCache(TimeProvider timeProvider)
{
    /// <summary>缓存有效期（文档口径：保存后约 60 秒内生效）</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>读取有效缓存；过期条目在被读取时顺带移除。</summary>
    public bool TryGet(string slotKey, out string? content)
    {
        if (_entries.TryGetValue(slotKey, out var entry))
        {
            if (entry.ExpiresAt > timeProvider.GetUtcNow())
            {
                content = entry.Content;
                return true;
            }

            _entries.TryRemove(slotKey, out _);
        }

        content = null;
        return false;
    }

    /// <summary>写入缓存（<paramref name="content"/> 为 null 表示「资产缺失」，同样缓存 60 秒）。</summary>
    public void Set(string slotKey, string? content)
        => _entries[slotKey] = new Entry(content, timeProvider.GetUtcNow().Add(Ttl));

    /// <summary>清理全部槽位缓存（测试与运维排障用）。</summary>
    public void Clear() => _entries.Clear();

    private sealed record Entry(string? Content, DateTimeOffset ExpiresAt);
}
