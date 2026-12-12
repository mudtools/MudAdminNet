using MudAdmin.Api.Contracts.Caching;

namespace MudAdmin.UnitTests.Testing;

/// <summary>内存版缓存端口（会话/令牌测试共用；SETNX 与集合语义按真实行为实现，忽略 TTL）</summary>
internal sealed class MemoryCacheStore : ICacheStore
{
    private readonly Dictionary<string, object?> _store = [];

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
        => Task.FromResult(_store.TryGetValue(key, out var value) ? (T?)value : default);

    public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (_store.TryGetValue(key, out var value) && value is T typed)
            {
                result[key] = typed;
            }
        }
        return Task.FromResult<IReadOnlyDictionary<string, T>>(result);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        _store[key] = value;
        return Task.CompletedTask;
    }

    public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
        CancellationToken ct = default)
    {
        foreach (var (key, value) in values)
        {
            _store[key] = value;
        }
        return Task.CompletedTask;
    }

    public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
        CancellationToken ct = default)
    {
        if (_store.ContainsKey(key))
        {
            return Task.FromResult(false);
        }
        _store[key] = value;
        return Task.FromResult(true);
    }

    public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
        => Task.FromResult(_store.Remove(key));

    public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => Task.CompletedTask;

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
        => Task.FromResult(_store.ContainsKey(key));

    public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var next = _store.TryGetValue(key, out var v) && v is long current ? current + 1 : 1L;
        _store[key] = next;
        return Task.FromResult(next);
    }

    public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default)
    {
        var value = _store.TryGetValue(key, out var v) ? (T?)v : default;
        _store.Remove(key);
        return Task.FromResult(value);
    }

    public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var set = _store.TryGetValue(key, out var v) && v is HashSet<string> s ? s : [];
        set.Add(member);
        _store[key] = set;
        return Task.CompletedTask;
    }

    public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
    {
        if (_store.TryGetValue(key, out var v) && v is HashSet<string> set)
        {
            set.Remove(member);
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>(
            _store.TryGetValue(key, out var v) && v is HashSet<string> set ? set.ToList() : []);
}