using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Spel;

/// <summary>流程 SpEL 表达式分页（componentName/methodName 模糊，其余等值）</summary>
public sealed record GetFlowSpelPageQuery(
    PageQuery Page,
    string? ComponentName,
    string? MethodName,
    string? MethodParams,
    string? ViewSpel,
    string? Status,
    string? Remark,
    string? Keyword) : IQuery<PageResult<FlowSpelVo>>;

/// <summary>流程 SpEL 表达式详情</summary>
public sealed record GetFlowSpelQuery(long Id) : IQuery<FlowSpelVo?>;
