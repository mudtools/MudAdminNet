using Mediator;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysDictQueryHandlers.cs —— 允许 FreeSql ISelect→DTO 直出，
// ORM 类型不得出现在应用层。

// ── 字典类型 ──────────────────────────────────────────────

/// <summary>分页查询字典类型（dictName/dictType 模糊）</summary>
public sealed record GetSysDictTypePageQuery(PageQuery Page, string? DictName, string? DictType, string? Keyword)
    : IQuery<PageResult<SysDictTypeVo>>;

/// <summary>字典类型详情</summary>
public sealed record GetSysDictTypeQuery(long DictId) : IQuery<SysDictTypeVo?>;

/// <summary>字典类型下拉选择</summary>
public sealed record GetDictTypeOptionsQuery : IQuery<IReadOnlyList<SysDictTypeVo>>;

// ── 字典数据 ──────────────────────────────────────────────

/// <summary>分页查询字典数据（dictSort 等值/dictLabel 模糊/dictType 等值）</summary>
public sealed record GetSysDictDataPageQuery(PageQuery Page, int? DictSort, string? DictLabel, string? DictType,
    string? Keyword) : IQuery<PageResult<SysDictDataVo>>;

/// <summary>字典数据详情</summary>
public sealed record GetSysDictDataQuery(long DictCode) : IQuery<SysDictDataVo?>;

/// <summary>
/// 按字典类型取字典数据
/// 缓存优先 sys_dict:{type}，未命中查询并回填；无数据返回空列表。
public sealed record GetDictDataByTypeQuery(string DictType) : IQuery<IReadOnlyList<SysDictDataVo>>;

/// <summary>
/// 按多个字典类型批量取字典数据：每个类型缓存优先，未命中的合并为一个 IN 查询回源并回填；
/// 结果按类型分组（请求过的空类型返回空列表）。供页面一次拉取多个字典，减少并发请求。
/// </summary>
public sealed record GetDictDataByTypesQuery(string[] DictTypes)
    : IQuery<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>>;

/// <summary>字典类型导出</summary>
public sealed record GetSysDictTypeExportQuery(string? DictName, string? DictType, string? Keyword)
    : IQuery<IReadOnlyList<SysDictTypeVo>>;

/// <summary>字典数据导出</summary>
public sealed record GetSysDictDataExportQuery(int? DictSort, string? DictLabel, string? DictType, string? Keyword)
    : IQuery<IReadOnlyList<SysDictDataVo>>;
