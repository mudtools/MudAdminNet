using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>待办任务分页（对应源 pageByTaskWait：All=false 仅当前用户，All=true 全部）</summary>
public sealed record GetFlowTaskWaitPageQuery(PageQuery Page, FlowTaskBo Filter, bool All)
    : IQuery<PageResult<FlowTaskVo>>;

/// <summary>已办任务分页（对应源 pageByTaskFinish：All=false 仅当前用户，All=true 全部）</summary>
public sealed record GetFlowTaskFinishPageQuery(PageQuery Page, FlowTaskBo Filter, bool All)
    : IQuery<PageResult<FlowHisTaskVo>>;

/// <summary>抄送任务分页（对应源 pageByTaskCopy：flow_cc 接收人为当前用户）</summary>
public sealed record GetFlowTaskCopyPageQuery(PageQuery Page, FlowTaskBo Filter) : IQuery<PageResult<FlowTaskVo>>;

/// <summary>任务详情（对应源 GET /workflow/task/getTask/{taskId}）</summary>
public sealed record GetFlowTaskQuery(long TaskId) : IQuery<FlowTaskVo?>;

/// <summary>按流程编码读取最新可发起定义及设计修订号，供业务发起页提交时校验</summary>
public sealed record GetFlowStartContextQuery(string FlowCode) : IQuery<FlowStartContextVo>;

/// <summary>任务办理人列表（对应源 GET /workflow/task/currentTaskAllUser/{taskId}）</summary>
public sealed record GetCurrentTaskUsersQuery(long TaskId) : IQuery<IReadOnlyList<WorkflowTaskUserVo>>;

/// <summary>
/// 下一节点列表（对应源 POST /workflow/task/getNextNodeList）：
/// 从当前任务节点按 PASS 跳转做广度优先遍历，网关分支按条件求值（变量缺失的分支跳过）。
/// </summary>
public sealed record GetNextNodeListQuery(long TaskId, Dictionary<string, object?>? Variables)
    : IQuery<IReadOnlyList<WorkflowNodeVo>>;

/// <summary>可退回节点列表（对应源 GET /workflow/task/getBackTaskNode/{taskId}/{nowNodeCode}）</summary>
public sealed record GetBackTaskNodesQuery(long TaskId, string NowNodeCode) : IQuery<IReadOnlyList<WorkflowNodeVo>>;

/// <summary>强制跳转候选节点（当前定义的中间节点，排除待办所在节点）</summary>
public sealed record GetJumpTargetNodesQuery(long TaskId) : IQuery<IReadOnlyList<WorkflowNodeVo>>;
