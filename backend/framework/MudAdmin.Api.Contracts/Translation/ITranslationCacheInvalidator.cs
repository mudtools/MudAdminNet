namespace MudAdmin.Api.Contracts.Translation;

/// <summary>
/// 翻译缓存精确失效端口：用户/部门/OSS 的写命令在数据变更后调用，
/// 把"改名最坏可见延迟"从 TTL 缩短为即时，同时保留 TTL 作为兜底（旁路写入仍会在 TTL 后收敛）。
/// 只清理 `trans:{typeKey}:{id}`，不触碰其他缓存。
/// </summary>
public interface ITranslationCacheInvalidator
{
    /// <summary>失效单个 ID 的翻译缓存</summary>
    Task InvalidateAsync(string typeKey, long id, CancellationToken ct = default);

    /// <summary>失效一批 ID 的翻译缓存</summary>
    Task InvalidateAsync(string typeKey, IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
