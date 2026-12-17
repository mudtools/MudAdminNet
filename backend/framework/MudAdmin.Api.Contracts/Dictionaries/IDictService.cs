using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Api.Contracts.Dictionaries;

/// <summary>
/// 通用字典服务端口。
/// 全部读取走"缓存优先 → 库兜底"语义（sys_dict:{type} / sys_dict_type:{type}），
/// 是字典缓存迁移的对外门面：翻译、菜单、其它模块的字典标签/键值转换统一经此端口，
/// 实现位于 Infrastructure.Dictionaries.DictService。
/// </summary>
public interface IDictService
{
    /// <summary>
    /// 按字典类型取全部字典数据。
    /// 缓存未命中 → 按 dict_sort 升序查询并回填；空类型返回空列表（防缓存穿透）。
    /// </summary>
    Task<IReadOnlyList<SysDictDataVo>> GetDictDataByTypeAsync(string dictType, CancellationToken ct = default);

    /// <summary>
    /// 按多个字典类型批量取数据：每个类型各自走"缓存优先 → 库兜底 → 回填"，
    /// 未命中的类型合并为一个 IN 查询；结果按类型分组，请求过的空类型返回空列表。
    /// 供页面一次拉取多个字典，减少并发请求次数。
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>> GetDictDataByTypesAsync(
        IReadOnlyCollection<string> dictTypes, CancellationToken ct = default);

    /// <summary>
    /// 按字典类型取字典类型信息。
    /// </summary>
    Task<SysDictTypeVo?> GetDictTypeByTypeAsync(string dictType, CancellationToken ct = default);

    /// <summary>
    /// 根据字典类型与字典键值取字典标签（支持按分隔符批量转换）。
    /// </summary>
    Task<string?> GetDictLabelAsync(string dictType, string? dictValue, string? separator, CancellationToken ct = default);

    /// <summary>
    /// 根据字典类型与字典标签取字典键值（支持按分隔符批量转换）。
    /// </summary>
    Task<string?> GetDictValueAsync(string dictType, string? dictLabel, string? separator, CancellationToken ct = default);

    /// <summary>
    /// 获取字典类型下全部键值对（dictValue → dictLabel，保证插入顺序）。
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetAllDictAsync(string dictType, CancellationToken ct = default);
}