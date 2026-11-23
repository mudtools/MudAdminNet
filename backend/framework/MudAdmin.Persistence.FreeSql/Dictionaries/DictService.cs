using FreeSql;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Dictionaries;

/// <summary>
/// 通用字典服务实现（对应源 SysDictTypeServiceImpl 的 DictService 方法族）。
/// 缓存语义与源对齐：字典数据列表 @Cacheable(SYS_DICT, key=dictType)、字典类型 @Cacheable(SYS_DICT_TYPE, key=dictType)，
/// 键为 <c>sys_dict:{dictType}</c> / <c>sys_dict_type:{dictType}</c>；缓存由字典 CRUD 用例负责失效/回填，
/// 本服务只做"缓存优先 → 查询回填"的读路径。
/// </summary>
public sealed class DictService(IFreeSql fsql, ISysDictDataReader dictDataReader, ICacheStore cache) : IDictService
{
    public async Task<IReadOnlyList<SysDictDataVo>> GetDictDataByTypeAsync(string dictType, CancellationToken ct = default)
    {
        var cacheKey = CacheConstants.SysDictKey + dictType;

        var cached = await cache.GetAsync<List<SysDictDataVo>>(cacheKey, ct);
        if (cached is not null)
        {
            return cached;
        }

        // 未命中 → 读侧端口按 dict_sort 升序投影并回填；空类型缓存空列表（对应源 @Cacheable 无 data 防穿透）
        var list = await dictDataReader.GetByTypeAsync(dictType, ct);
        await cache.SetAsync(cacheKey, list.ToList(), null, ct);
        return list;
    }

    public async Task<SysDictTypeVo?> GetDictTypeByTypeAsync(string dictType, CancellationToken ct = default)
    {
        var cacheKey = CacheConstants.SysDictTypeKey + dictType;

        var cached = await cache.GetAsync<SysDictTypeVo>(cacheKey, ct);
        if (cached is not null)
        {
            return cached;
        }

        var entity = await fsql.Select<SysDictType>().Where(a => a.DictType == dictType).FirstAsync(ct);
        if (entity is null)
        {
            return null;
        }

        var vo = new SysDictTypeVo
        {
            DictId = entity.DictId,
            DictName = entity.DictName,
            DictType = entity.DictType,
            Remark = entity.Remark,
            CreateTime = entity.CreateTime
        };
        await cache.SetAsync(cacheKey, vo, null, ct);
        return vo;
    }

    public async Task<string?> GetDictLabelAsync(string dictType, string? dictValue, string? separator, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(dictValue))
        {
            return string.Empty;
        }

        var datas = await GetDictDataByTypeAsync(dictType, ct);
        if (datas.Count == 0)
        {
            return string.Empty;
        }

        // 字典键值无唯一索引（sys_dict_data 允许重复 dict_value）：indexer 覆盖写对齐源端 LinkedHashMap.put，
        // 避免 ToDictionary 抛重复键异常把整次导出/翻译打成 500
        var map = new Dictionary<string, string>();
        foreach (var data in datas)
        {
            map[data.DictValue ?? string.Empty] = data.DictLabel ?? string.Empty;
        }

        if (!string.IsNullOrEmpty(separator) && dictValue.Contains(separator, StringComparison.Ordinal))
        {
            return string.Join(separator, dictValue.Split(separator)
                .Select(v => map.GetValueOrDefault(v, string.Empty)));
        }
        return map.GetValueOrDefault(dictValue, string.Empty);
    }

    public async Task<string?> GetDictValueAsync(string dictType, string? dictLabel, string? separator, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(dictLabel))
        {
            return string.Empty;
        }

        var datas = await GetDictDataByTypeAsync(dictType, ct);
        if (datas.Count == 0)
        {
            return string.Empty;
        }

        // 同上：标签重复时以最后一条为准，不做重复键抛出
        var map = new Dictionary<string, string>();
        foreach (var data in datas)
        {
            map[data.DictLabel ?? string.Empty] = data.DictValue ?? string.Empty;
        }

        if (!string.IsNullOrEmpty(separator) && dictLabel.Contains(separator, StringComparison.Ordinal))
        {
            return string.Join(separator, dictLabel.Split(separator)
                .Select(l => map.GetValueOrDefault(l, string.Empty)));
        }
        return map.GetValueOrDefault(dictLabel, string.Empty);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetAllDictAsync(string dictType, CancellationToken ct = default)
    {
        var datas = await GetDictDataByTypeAsync(dictType, ct);
        if (datas.Count == 0)
        {
            return new Dictionary<string, string>();
        }

        // 保证遍历顺序与列表一致（对应源 LinkedHashMap）
        var map = new Dictionary<string, string>();
        foreach (var data in datas)
        {
            map[data.DictValue ?? string.Empty] = data.DictLabel ?? string.Empty;
        }
        return map;
    }
}