using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>流程 SpEL 表达式分页（对应源 GET /workflow/spel/list；componentName/methodName 模糊，其余等值）</summary>
public sealed record GetFlowSpelPageQuery(
    PageQuery Page,
    string? ComponentName,
    string? MethodName,
    string? MethodParams,
    string? ViewSpel,
    string? Status,
    string? Remark,
    string? Keyword) : IQuery<PageResult<FlowSpelVo>>;

/// <summary>流程 SpEL 表达式详情（对应源 GET /workflow/spel/{id}）</summary>
public sealed record GetFlowSpelQuery(long Id) : IQuery<FlowSpelVo?>;
