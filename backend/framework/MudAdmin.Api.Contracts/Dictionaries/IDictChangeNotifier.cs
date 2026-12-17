namespace MudAdmin.Api.Contracts.Dictionaries;

/// <summary>
/// 字典变更通知端口：递增全局版本并广播到 <c>dict:changed</c> 主题（见 <see cref="MudAdmin.SharedKernel.Constants.CacheConstants.SysDictChangedTopic"/>），
/// 供在线端失效内存缓存（多标签页/多端一致）。
/// <para>未配置缓存连接时退化为本地失效（返回版本 0、不发布），与跨实例快照失效同口径容错。</para>
/// </summary>
public interface IDictChangeNotifier
{
    /// <summary>发布一次字典变更：版本自增 + 主题广播，返回新版本（无缓存通道时为 0）。</summary>
    Task<long> NotifyChangedAsync(IReadOnlyCollection<string> dictTypes, CancellationToken ct = default);

    /// <summary>读取当前字典版本（无缓存通道时为 0），供在线端轻量校验。</summary>
    Task<long> GetVersionAsync(CancellationToken ct = default);
}
