using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>待办任务分页（对应源 pageByTaskWait：All=false 仅当前用户，All=true 全部）</summary>
public sealed record GetFlowTaskWaitPageQuery(PageQuery Page, FlowTaskBo Filter, bool All)
    : IQuery<PageResult<FlowTaskVo>>;

/// <summary>已办任务分页（对应源 pageByTaskFinish：All=false 仅当前用户，All=true 全部）</summary>
public sealed record GetFlowTaskFinishPageQuery(PageQuery Page, FlowTaskBo Filter, bool All)
    : IQuery<PageResult<FlowHisTaskVo>>;

/// <summary>抄送任务分页（对应源 pageByTaskCopy：flow_user.type=4 且 processed_by=当前用户）</summary>
public sealed record GetFlowTaskCopyPageQuery(PageQuery Page, FlowTaskBo Filter) : IQuery<PageResult<FlowTaskVo>>;

/// <summary>任务详情（对应源 GET /workflow/task/getTask/{taskId}）</summary>
public sealed record GetFlowTaskQuery(long TaskId) : IQuery<FlowTaskVo?>;

/// <summary>任务办理人列表（对应源 GET /workflow/task/currentTaskAllUser/{taskId}）</summary>
public sealed record GetCurrentTaskUsersQuery(long TaskId) : IQuery<IReadOnlyList<WorkflowTaskUserVo>>;
