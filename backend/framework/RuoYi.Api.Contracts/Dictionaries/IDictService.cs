using RuoYi.Api.Contracts.Dtos.System;

namespace RuoYi.Api.Contracts.Dictionaries;

/// <summary>
/// 通用字典服务端口（对应源 ruoyi-common-core 的 DictService）。
/// 全部读取走"缓存优先 → 库兜底"语义（sys_dict:{type} / sys_dict_type:{type}），
/// 是字典缓存迁移的对外门面：翻译、菜单、其它模块的字典标签/键值转换统一经此端口，
/// 实现位于 Infrastructure.Dictionaries.DictService。
/// </summary>
public interface IDictService
{
    /// <summary>
    /// 按字典类型取全部字典数据（对应源 selectDictDataByType + @Cacheable(SYS_DICT)）。
    /// 缓存未命中 → 按 dict_sort 升序查询并回填；空类型返回空列表（防缓存穿透）。
    /// </summary>
    Task<IReadOnlyList<SysDictDataVo>> GetDictDataByTypeAsync(string dictType, CancellationToken ct = default);

    /// <summary>
    /// 按字典类型取字典类型信息（对应源 selectDictTypeByType + @Cacheable(SYS_DICT_TYPE)）。
    /// </summary>
    Task<SysDictTypeVo?> GetDictTypeByTypeAsync(string dictType, CancellationToken ct = default);

    /// <summary>
    /// 根据字典类型与字典键值取字典标签（对应源 getDictLabel；支持按分隔符批量转换）。
    /// </summary>
    Task<string?> GetDictLabelAsync(string dictType, string? dictValue, string? separator, CancellationToken ct = default);

    /// <summary>
    /// 根据字典类型与字典标签取字典键值（对应源 getDictValue；支持按分隔符批量转换）。
    /// </summary>
    Task<string?> GetDictValueAsync(string dictType, string? dictLabel, string? separator, CancellationToken ct = default);

    /// <summary>
    /// 获取字典类型下全部键值对（dictValue → dictLabel，保证插入顺序，对应源 getAllDictByDictType）。
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetAllDictAsync(string dictType, CancellationToken ct = default);
}