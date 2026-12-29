using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程任务控制器（查询端点；办理类写端点随引擎切片补齐）。
/// beginTime/endTime 沿用源端 params[beginTime] 绑定，按 ISO 8601 解析为半开区间 [begin, end)。
/// </summary>
[ApiController]
[OperLog("流程任务")]
[Route("workflow/task")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class FlowTaskController(IMediator mediator) : ControllerBase
{
    /// <summary>我的待办（GET /workflow/task/pageByTaskWait）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询我的待办", Target = "流程任务")]
    [HttpGet("pageByTaskWait")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<PageResult<FlowTaskVo>>> PageByTaskWait([FromQuery] FlowTaskBo task,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page, CancellationToken ct)
    {
        ApplyDateRange(task, beginTime, endTime);
        return R.Ok(await mediator.Send(new GetFlowTaskWaitPageQuery(page, task, false), ct));
    }

    /// <summary>我的已办（GET /workflow/task/pageByTaskFinish）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询我的已办", Target = "流程任务")]
    [HttpGet("pageByTaskFinish")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<PageResult<FlowHisTaskVo>>> PageByTaskFinish([FromQuery] FlowTaskBo task,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page, CancellationToken ct)
    {
        ApplyDateRange(task, beginTime, endTime);
        return R.Ok(await mediator.Send(new GetFlowTaskFinishPageQuery(page, task, false), ct));
    }

    /// <summary>全部待办（GET /workflow/task/pageByAllTaskWait）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询全部待办", Target = "流程任务")]
    [HttpGet("pageByAllTaskWait")]
    [ClientAccess("admin", "pc")]
    [RequirePermission("workflow:task:all")]
    public async Task<R<PageResult<FlowTaskVo>>> PageByAllTaskWait([FromQuery] FlowTaskBo task,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page, CancellationToken ct)
    {
        ApplyDateRange(task, beginTime, endTime);
        return R.Ok(await mediator.Send(new GetFlowTaskWaitPageQuery(page, task, true), ct));
    }

    /// <summary>全部已办（GET /workflow/task/pageByAllTaskFinish）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询全部已办", Target = "流程任务")]
    [HttpGet("pageByAllTaskFinish")]
    [ClientAccess("admin", "pc")]
    [RequirePermission("workflow:task:all")]
    public async Task<R<PageResult<FlowHisTaskVo>>> PageByAllTaskFinish([FromQuery] FlowTaskBo task,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page, CancellationToken ct)
    {
        ApplyDateRange(task, beginTime, endTime);
        return R.Ok(await mediator.Send(new GetFlowTaskFinishPageQuery(page, task, true), ct));
    }

    /// <summary>我的抄送（GET /workflow/task/pageByTaskCopy）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询我的抄送", Target = "流程任务")]
    [HttpGet("pageByTaskCopy")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<PageResult<FlowTaskVo>>> PageByTaskCopy([FromQuery] FlowTaskBo task,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page, CancellationToken ct)
    {
        ApplyDateRange(task, beginTime, endTime);
        return R.Ok(await mediator.Send(new GetFlowTaskCopyPageQuery(page, task), ct));
    }

    /// <summary>
    /// 解析查询区间为 UTC 半开区间：纯日期上界自动 +1 天；带偏移按偏移归一，无偏移按 UTC。
    /// </summary>
    private static void ApplyDateRange(FlowTaskBo task, string? begin, string? end)
    {
        task.BeginTime = QueryDateRange.Begin(begin);
        task.EndTime = QueryDateRange.EndExclusive(end);
    }

    /// <summary>移动任务只读详情与可用动作（待办 id 或已办/抄送历史任务 id）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询移动任务详情", Target = "流程任务", TargetRouteKey = "taskId")]
    [HttpGet("mobile/{taskId:long}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<MobileTaskDetailVo>> GetMobileTask(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetMobileTaskQuery(taskId), ct));

    /// <summary>任务详情（GET /workflow/task/getTask/{taskId}）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询任务详情", Target = "流程任务", TargetRouteKey = "taskId")]
    [HttpGet("getTask/{taskId:long}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<FlowTaskVo?>> GetTask(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowTaskQuery(taskId), ct));

    /// <summary>任务办理人列表（GET /workflow/task/currentTaskAllUser/{taskId}）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询任务办理人", Target = "流程任务", TargetRouteKey = "taskId")]
    [HttpGet("currentTaskAllUser/{taskId:long}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<IReadOnlyList<WorkflowTaskUserVo>>> CurrentTaskAllUser(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetCurrentTaskUsersQuery(taskId), ct));

    /// <summary>业务发起上下文（GET /workflow/task/startContext/{flowCode}）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询流程发起上下文", Target = "流程定义", TargetRouteKey = "flowCode")]
    [HttpGet("startContext/{flowCode}")]
    [RequirePermission("workflow:task:edit")]
    public async Task<R<FlowStartContextVo>> GetStartContext(string flowCode, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowStartContextQuery(flowCode), ct));

    /// <summary>发起流程（POST /workflow/task/startWorkFlow；返回实例 id 与申请节点待办 id）</summary>
    [HttpPost("startWorkFlow")]
    [RepeatSubmit(UseIdempotencyKey = true)]
    [RequirePermission("workflow:task:start")]
    [OperLog("流程任务", BusinessType.Insert, Action = "发起流程", Target = "流程实例")]
    public async Task<R<FlowStartVo>> StartWorkFlow([FromBody] FlowStartBo body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new StartFlowCommand(body,
            FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey)), ct));

    /// <summary>办理任务（POST /workflow/task/completeTask：通过/退回/任意跳转）</summary>
    [HttpPost("completeTask")]
    [RepeatSubmit(UseIdempotencyKey = true)]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "完成任务", Target = "流程任务")]
    public async Task<R<bool>> CompleteTask([FromBody] FlowCompleteBo body,
        [FromHeader(Name = "X-Expected-Version")] string? expectedVersion,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new CompleteFlowTaskCommand(body,
            FlowTaskWriteCoordinator.ParseExpectedVersion(expectedVersion),
            FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey)), ct));

    /// <summary>
    /// 批量审批（POST /workflow/task/batchApprove；本端新增）：
    /// 逐条独立事务通过，返回成功条数与失败明细（部分失败不影响成功项）。
    /// </summary>
    [HttpPost("batchApprove")]
    [ClientAccess("admin", "pc")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:batch")]
    [OperLog("流程任务", BusinessType.Update, Action = "批量审批", Target = "流程任务")]
    public async Task<R<FlowBatchApproveVo>> BatchApprove([FromBody] FlowBatchApproveBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new BatchApproveFlowTasksCommand(body), ct));

    /// <summary>终止流程（POST /workflow/task/terminationTask）</summary>
    [HttpPost("terminationTask")]
    [ClientAccess("admin", "pc")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "终止流程", Target = "流程实例")]
    public async Task<R<bool>> TerminationTask([FromBody] FlowTerminateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new TerminateFlowTaskCommand(body), ct));

    /// <summary>下一节点列表（POST /workflow/task/getNextNodeList；条件按变量试算）</summary>
    [HttpPost("getNextNodeList")]
    [RequirePermission("workflow:task:list")]
    [OperLog("流程任务", BusinessType.Query, Action = "查询下一节点", Target = "流程任务")]
    public async Task<R<IReadOnlyList<WorkflowNodeVo>>> GetNextNodeList([FromBody] FlowNextNodeBo body,
        CancellationToken ct)
    {
        if (body.TaskId is not { } taskId)
        {
            throw new ServiceException("任务id不能为空");
        }
        return R.Ok(await mediator.Send(new GetNextNodeListQuery(taskId, body.Variables), ct));
    }

    /// <summary>任务协作操作（POST /workflow/task/taskOperation/{taskOperation}）：
    /// delegateTask / transferTask / addSignature / reductionSignature。</summary>
    [HttpPost("taskOperation/{taskOperation}")]
    [RepeatSubmit(UseIdempotencyKey = true)]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "任务操作", Target = "流程任务", TargetRouteKey = "taskOperation")]
    public async Task<R<bool>> TaskOperation(string taskOperation, [FromBody] FlowTaskOperationBo body,
        [FromHeader(Name = "X-Expected-Version")] string? expectedVersion,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new FlowTaskOperationCommand(taskOperation, body,
            FlowTaskWriteCoordinator.ParseExpectedVersion(expectedVersion),
            FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey)), ct));

    /// <summary>驳回到申请人（POST /workflow/task/backProcess）</summary>
    [HttpPost("backProcess")]
    [RepeatSubmit(UseIdempotencyKey = true)]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "退回流程", Target = "流程实例")]
    public async Task<R<bool>> BackProcess([FromBody] FlowBackProcessBo body,
        [FromHeader(Name = "X-Expected-Version")] string? expectedVersion,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new BackProcessCommand(body,
            FlowTaskWriteCoordinator.ParseExpectedVersion(expectedVersion),
            FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey)), ct));

    /// <summary>
    /// 拿回（POST /workflow/task/takeBack；本端新增）：
    /// 按"已办"历史任务 id 撤回自己刚办结的任务，流程回到该节点重新待办。
    /// </summary>
    [HttpPost("takeBack")]
    [ClientAccess("admin", "pc")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "撤回任务", Target = "流程任务")]
    public async Task<R<bool>> TakeBack([FromBody] FlowTakeBackBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new TakeBackFlowTaskCommand(body), ct));

    /// <summary>
    /// 认领候选任务（POST /workflow/task/claimTask/{taskId}；本端新增）：
    /// 仅节点「无人可审」兜底为 candidate 且尚无办理人的待办可认领，认领后按普通待办办理。
    /// </summary>
    [HttpPost("claimTask/{taskId:long}")]
    [RepeatSubmit(UseIdempotencyKey = true)]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "认领任务", Target = "流程任务", TargetRouteKey = "taskId")]
    public async Task<R<bool>> ClaimTask(long taskId,
        [FromHeader(Name = "X-Expected-Version")] string? expectedVersion,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new ClaimFlowTaskCommand(taskId,
            FlowTaskWriteCoordinator.ParseExpectedVersion(expectedVersion),
            FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey)), ct));

    /// <summary>
    /// 标记抄送已读（POST /workflow/task/ccRead/{hisTaskId}；本端新增）：
    /// 仅本人的抄送行可标记，重复标记幂等。
    /// </summary>
    [HttpPost("ccRead/{hisTaskId:long}")]
    [RequirePermission("workflow:task:list")]
    [OperLog("流程任务", BusinessType.Update, Action = "标记抄送已读", Target = "流程任务", TargetRouteKey = "hisTaskId")]
    public async Task<R<bool>> MarkCcRead(long hisTaskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new MarkFlowCcReadCommand(hisTaskId), ct));

    /// <summary>
    /// 强制跳转（POST /workflow/task/jump；本端新增）：
    /// 管理员跳过当前待办直接落到指定审批节点，目标节点白名单与状态合法性由引擎判定。
    /// </summary>
    [HttpPost("jump")]
    [ClientAccess("admin", "pc")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "强制跳转", Target = "流程实例")]
    public async Task<R<bool>> Jump([FromBody] FlowJumpBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new JumpFlowTaskCommand(body), ct));

    /// <summary>强制跳转候选节点（GET /workflow/task/getJumpTaskNode/{taskId}；当前定义的中间节点）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询跳转节点", Target = "流程任务", TargetRouteKey = "taskId")]
    [HttpGet("getJumpTaskNode/{taskId:long}")]
    [ClientAccess("admin", "pc")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<IReadOnlyList<WorkflowNodeVo>>> GetJumpTaskNode(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetJumpTargetNodesQuery(taskId), ct));

    /// <summary>批量改派（PUT /workflow/task/updateAssignee/{userId}）</summary>
    [HttpPut("updateAssignee/{userId}")]
    [ClientAccess("admin", "pc")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "变更办理人", Target = "流程任务", TargetRouteKey = "userId")]
    public async Task<R<bool>> UpdateAssignee([FromRoute] string userId, [FromBody] List<long> taskIdList,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateTaskAssigneeCommand(taskIdList, userId), ct));

    /// <summary>催办（POST /workflow/task/urgeTask；返回通知人数）</summary>
    [HttpPost("urgeTask")]
    [ClientAccess("admin", "pc")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "催办任务", Target = "流程任务")]
    public async Task<R<int>> UrgeTask([FromBody] FlowUrgeTaskBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UrgeFlowTaskCommand(body), ct));

    /// <summary>可退回节点列表（GET /workflow/task/getBackTaskNode/{taskId}/{nowNodeCode}）</summary>
    [OperLog("流程任务", BusinessType.Query, Action = "查询可退回节点", Target = "流程任务", TargetRouteKey = "taskId")]
    [HttpGet("getBackTaskNode/{taskId:long}/{nowNodeCode}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<IReadOnlyList<WorkflowNodeVo>>> GetBackTaskNode(long taskId, [FromRoute] string nowNodeCode,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetBackTaskNodesQuery(taskId, nowNodeCode), ct));
}


