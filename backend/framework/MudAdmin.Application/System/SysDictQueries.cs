using Mediator;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysDictQueryHandlers.cs —— 允许 FreeSql ISelect→DTO 直出，
// ORM 类型不得出现在应用层。

// ── 字典类型 ──────────────────────────────────────────────

/// <summary>分页查询字典类型（对应源 GET /system/dict/type/list；dictName/dictType 模糊）</summary>
public sealed record GetSysDictTypePageQuery(PageQuery Page, string? DictName, string? DictType, string? Keyword)
    : IQuery<PageResult<SysDictTypeVo>>;

/// <summary>字典类型详情（对应源 GET /system/dict/type/{dictId}）</summary>
public sealed record GetSysDictTypeQuery(long DictId) : IQuery<SysDictTypeVo?>;

/// <summary>字典类型下拉选择（对应源 GET /system/dict/type/optionselect → selectDictTypeAll）</summary>
public sealed record GetDictTypeOptionsQuery : IQuery<IReadOnlyList<SysDictTypeVo>>;

// ── 字典数据 ──────────────────────────────────────────────

/// <summary>分页查询字典数据（对应源 GET /system/dict/data/list；dictSort 等值/dictLabel 模糊/dictType 等值）</summary>
public sealed record GetSysDictDataPageQuery(PageQuery Page, int? DictSort, string? DictLabel, string? DictType,
    string? Keyword) : IQuery<PageResult<SysDictDataVo>>;

/// <summary>字典数据详情（对应源 GET /system/dict/data/{dictCode}）</summary>
public sealed record GetSysDictDataQuery(long DictCode) : IQuery<SysDictDataVo?>;

/// <summary>
/// 按字典类型取字典数据（对应源 GET /system/dict/data/type/{dictType} → selectDictDataByType；
/// 缓存优先 sys_dict:{type}，未命中查询并回填；无数据返回空列表）。
/// </summary>
public sealed record GetDictDataByTypeQuery(string DictType) : IQuery<IReadOnlyList<SysDictDataVo>>;