using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Platform.Storage.Serialization.Translation;

/// <summary>
/// 翻译缓存精确失效实现：按 <see cref="CacheConstants.TranslationKey"/> 删除单键。
/// 失效失败不阻断写命令（翻译缓存有 TTL 兜底），由 <see cref="ICacheStore"/> 决定错误语义。
/// </summary>
public sealed class TranslationCacheInvalidator(ICacheStore cache) : ITranslationCacheInvalidator
{
    /// <inheritdoc />
    public Task InvalidateAsync(string typeKey, long id, CancellationToken ct = default)
        => cache.RemoveAsync(CacheConstants.TranslationKey(typeKey, id), ct);

    /// <inheritdoc />
    public async Task InvalidateAsync(string typeKey, IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        foreach (var id in ids)
        {
            await cache.RemoveAsync(CacheConstants.TranslationKey(typeKey, id), ct);
        }
    }
}
