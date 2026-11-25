using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Application.Monitor;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 缓存监控 Handler（对应源 CacheController.getInfo）：
/// INFO（扁平化）+ 当前库键数 + commandstats（name=调用次数），与源端三字段契约一致。
/// </summary>
public sealed class GetCacheMonitorQueryHandler(ICacheAdmin cacheAdmin)
    : IQueryHandler<GetCacheMonitorQuery, CacheListInfoVo>
{
    public async ValueTask<CacheListInfoVo> Handle(GetCacheMonitorQuery query, CancellationToken cancellationToken)
    {
        var info = await cacheAdmin.GetServerInfoAsync(null, cancellationToken);
        var dbSize = await cacheAdmin.GetDatabaseSizeAsync(cancellationToken);
        var stats = await cacheAdmin.GetCommandStatsAsync(cancellationToken);

        return new CacheListInfoVo
        {
            Info = info,
            DbSize = dbSize,
            CommandStats = stats
                .Select(a => new CacheCommandStatVo { Name = a.Name, Value = a.Value })
                .ToList()
        };
    }
}
