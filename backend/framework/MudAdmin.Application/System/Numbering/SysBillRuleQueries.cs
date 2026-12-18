using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Persistence/ReadModels/System/SysBillRuleQueryHandlers.cs —— 允许 FreeSql ISelect→DTO 直出。

/// <summary>分页查询单据规则（编码/名称/分类模糊、状态等值、分类等值）</summary>
public sealed record GetSysBillRulePageQuery(
    PageQuery Page,
    string? Keyword,
    string? Category,
    string? Status) : IQuery<PageResult<SysBillRuleVo>>;

/// <summary>规则详情（含版本号与试算示例）</summary>
public sealed record GetSysBillRuleQuery(long Id) : IQuery<SysBillRuleVo?>;

/// <summary>规则选择器条目（仅正常状态，按 sort 升序）</summary>
public sealed record GetSysBillRuleOptionsQuery : IQuery<IReadOnlyList<SysBillRuleOptionVo>>;

/// <summary>计数器视图（规则 + 模板流水段 + 当前值）</summary>
public sealed record GetSysBillRuleSequenceQuery(long Id) : IQuery<SysBillRuleSequenceVo?>;

/// <summary>规则导出（筛选条件与分页查询一致，不分页）</summary>
public sealed record GetSysBillRuleExportQuery(
    string? Keyword,
    string? Category,
    string? Status) : IQuery<IReadOnlyList<SysBillRuleExportVo>>;
