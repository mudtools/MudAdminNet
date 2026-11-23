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
    public async ValueTask<CacheListInfoVo> Handle(GetCacheMonitorQuery query, CancellationToken ct)
    {
        var info = await cacheAdmin.GetServerInfoAsync(null, ct);
        var dbSize = await cacheAdmin.GetDatabaseSizeAsync(ct);
        var stats = await cacheAdmin.GetCommandStatsAsync(ct);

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
