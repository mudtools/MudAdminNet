using System.Globalization;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Persistence.FreeSql.Dictionaries;

/// <summary>
/// 字典变更通知实现：全局版本自增 + <c>dict:changed</c> 主题广播。
/// <para>缓存未配置（首次安装前）时退化为仅本地失效，不发布、版本恒 0。</para>
/// </summary>
public sealed partial class DictChangeNotifier(
    ICacheStore cache,
    IPubSubBus bus,
    IOptions<RedisOptions> redisOptions,
    ILogger<DictChangeNotifier> logger) : IDictChangeNotifier
{
    /// <inheritdoc />
    public async Task<long> NotifyChangedAsync(IReadOnlyCollection<string> dictTypes, CancellationToken ct = default)
    {
        if (!redisOptions.Value.IsConfigured)
        {
            return 0;
        }

        try
        {
            var version = await cache.IncrementAsync(CacheConstants.SysDictVersionKey, null, ct);
            var payload = JsonSerializer.Serialize(
                new DictChangedEvent(version.ToString(CultureInfo.InvariantCulture), DedupTypes(dictTypes)),
                JsonDefaults.Web);
            await bus.PublishAsync(CacheConstants.SysDictChangedTopic, payload, ct);
            return version;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 通知是旁路能力：失败不得让已完成的字典写操作报错或回滚
            Log.LogPublishFailed(logger, ex);
            return 0;
        }
    }

    /// <inheritdoc />
    public async Task<long> GetVersionAsync(CancellationToken ct = default)
    {
        if (!redisOptions.Value.IsConfigured)
        {
            return 0;
        }

        try
        {
            // 键不存在时实现返回默认值 0（等价于无缓存通道）
            return await cache.GetAsync<long>(CacheConstants.SysDictVersionKey, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogReadFailed(logger, ex);
            return 0;
        }
    }

    private static string[] DedupTypes(IReadOnlyCollection<string> dictTypes)
        => dictTypes.Where(static type => !string.IsNullOrWhiteSpace(type))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "字典变更广播失败，在线端退化为版本号轮询收敛")]
        public static partial void LogPublishFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "字典版本号读取失败，按未变更处理")]
        public static partial void LogReadFailed(ILogger logger, Exception exception);
    }
}
