using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>请假单分页（对应源 GET /workflow/leave/list：请假类型等值 + 天数区间，创建时间倒序）</summary>
public sealed record GetTestLeavePageQuery(PageQuery Page, TestLeaveBo Filter) : IQuery<PageResult<TestLeaveVo>>;

/// <summary>请假单列表（对应源导出：不分页）</summary>
public sealed record GetTestLeaveListQuery(TestLeaveBo Filter) : IQuery<IReadOnlyList<TestLeaveVo>>;

/// <summary>请假单详情（对应源 GET /workflow/leave/{id}；已发起时回填流程编码）</summary>
public sealed record GetTestLeaveQuery(long Id) : IQuery<TestLeaveVo?>;
