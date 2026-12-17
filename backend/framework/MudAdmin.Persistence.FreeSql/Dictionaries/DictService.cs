using FreeSql;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Dictionaries;

/// <summary>
/// 通用字典服务实现（DictService 方法族）。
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

        // 未命中 → 读侧端口按 dict_sort 升序投影并回填；空类型缓存空列表
        var list = await dictDataReader.GetByTypeAsync(dictType, ct);
        await cache.SetAsync(cacheKey, list.ToList(), null, ct);
        return list;
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>> GetDictDataByTypesAsync(
        IReadOnlyCollection<string> dictTypes, CancellationToken ct = default)
    {
        var types = dictTypes
            .Where(static type => !string.IsNullOrWhiteSpace(type))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var result = new Dictionary<string, IReadOnlyList<SysDictDataVo>>(StringComparer.Ordinal);
        if (types.Length == 0)
        {
            return result;
        }

        // 先收缓存命中，只把未命中的类型交给读侧批量回源，避免逐类型查库
        var missing = new List<string>(types.Length);
        foreach (var type in types)
        {
            var cached = await cache.GetAsync<List<SysDictDataVo>>(CacheConstants.SysDictKey + type, ct);
            if (cached is not null)
            {
                result[type] = cached;
            }
            else
            {
                missing.Add(type);
            }
        }

        if (missing.Count > 0)
        {
            var loaded = await dictDataReader.GetByTypesAsync(missing, ct);
            foreach (var type in missing)
            {
                // 无数据的类型同样回填空列表，防止缓存穿透（与单类型语义一致）
                var rows = loaded.TryGetValue(type, out var hit) ? hit : [];
                await cache.SetAsync(CacheConstants.SysDictKey + type, rows.ToList(), null, ct);
                result[type] = rows;
            }
        }

        return result;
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

        // 字典键值无唯一索引（sys_dict_data 允许重复 dict_value）：indexer 覆盖写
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

        // 保证遍历顺序与列表一致
        var map = new Dictionary<string, string>();
        foreach (var data in datas)
        {
            map[data.DictValue ?? string.Empty] = data.DictLabel ?? string.Empty;
        }
        return map;
    }
}