using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Dtos;
using RuoYi.SharedKernel.Utils;

using RuoYi.SharedKernel.Log;

namespace RuoYi.Modules.Workflow.Controllers;

/// <summary>
/// 流程任务控制器（对应源 FlwTaskController 的查询端点；办理类写端点随引擎切片补齐）。
/// beginTime/endTime 沿用源端 params[beginTime] 绑定，按 ISO 8601 解析为半开区间 [begin, end)。
/// </summary>
[ApiController]
[OperLog("流程任务")]
[Route("workflow/task")]
[Authorize]
public sealed class FlowTaskController(IMediator mediator) : ControllerBase
{
    /// <summary>我的待办（GET /workflow/task/pageByTaskWait）</summary>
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
    [HttpGet("pageByAllTaskWait")]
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
    [HttpGet("pageByAllTaskFinish")]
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
        task.BeginTime = DateUtils.TryParseDateTime(begin) is { } beginValue
            ? DateUtils.EnsureUtc(beginValue.Value)
            : null;
        task.EndTime = DateUtils.TryParseDateTime(end) is { } endValue
            ? DateUtils.EnsureUtc(endValue.IsDateOnly ? endValue.Value.AddDays(1) : endValue.Value)
            : null;
    }

    /// <summary>任务详情（GET /workflow/task/getTask/{taskId}）</summary>
    [HttpGet("getTask/{taskId:long}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<FlowTaskVo?>> GetTask(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowTaskQuery(taskId), ct));

    /// <summary>任务办理人列表（GET /workflow/task/currentTaskAllUser/{taskId}）</summary>
    [HttpGet("currentTaskAllUser/{taskId:long}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<IReadOnlyList<WorkflowTaskUserVo>>> CurrentTaskAllUser(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetCurrentTaskUsersQuery(taskId), ct));

    /// <summary>发起流程（POST /workflow/task/startWorkFlow；返回实例 id 与申请节点待办 id）</summary>
    [HttpPost("startWorkFlow")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Insert, Action = "发起流程", Target = "流程实例")]
    public async Task<R<FlowStartVo>> StartWorkFlow([FromBody] FlowStartBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new StartFlowCommand(body), ct));

    /// <summary>办理任务（POST /workflow/task/completeTask：通过/退回/任意跳转）</summary>
    [HttpPost("completeTask")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "完成任务", Target = "流程任务")]
    public async Task<R<bool>> CompleteTask([FromBody] FlowCompleteBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CompleteFlowTaskCommand(body), ct));

    /// <summary>终止流程（POST /workflow/task/terminationTask）</summary>
    [HttpPost("terminationTask")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "终止流程", Target = "流程实例")]
    public async Task<R<bool>> TerminationTask([FromBody] FlowTerminateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new TerminateFlowTaskCommand(body), ct));

    /// <summary>下一节点列表（POST /workflow/task/getNextNodeList；条件按变量试算）</summary>
    [HttpPost("getNextNodeList")]
    [RequirePermission("workflow:task:list")]
    [OperLog("流程任务", BusinessType.Other, Action = "查询下一节点", Target = "流程任务")]
    public async Task<R<IReadOnlyList<WorkflowNodeVo>>> GetNextNodeList([FromBody] FlowNextNodeBo body,
        CancellationToken ct)
    {
        if (body.TaskId is not { } taskId)
        {
            throw new ServiceException("任务id不能为空");
        }
        return R.Ok(await mediator.Send(new GetNextNodeListQuery(taskId, body.Variables), ct));
    }

    /// <summary>任务协作操作（POST /workflow/task/taskOperation/{taskOperation}：delegateTask/transferTask/addSignature/reductionSignature）</summary>
    [HttpPost("taskOperation/{taskOperation}")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "任务操作", Target = "流程任务", TargetRouteKey = "taskOperation")]
    public async Task<R<bool>> TaskOperation(string taskOperation, [FromBody] FlowTaskOperationBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new FlowTaskOperationCommand(taskOperation, body), ct));

    /// <summary>驳回到申请人（POST /workflow/task/backProcess）</summary>
    [HttpPost("backProcess")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "退回流程", Target = "流程实例")]
    public async Task<R<bool>> BackProcess([FromBody] FlowBackProcessBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new BackProcessCommand(body), ct));

    /// <summary>
    /// 拿回（POST /workflow/task/takeBack；本端新增）：
    /// 按"已办"历史任务 id 撤回自己刚办结的任务，流程回到该节点重新待办。
    /// </summary>
    [HttpPost("takeBack")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "撤回任务", Target = "流程任务")]
    public async Task<R<bool>> TakeBack([FromBody] FlowTakeBackBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new TakeBackFlowTaskCommand(body), ct));

    /// <summary>批量改派（PUT /workflow/task/updateAssignee/{userId}）</summary>
    [HttpPut("updateAssignee/{userId}")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "变更办理人", Target = "流程任务", TargetRouteKey = "userId")]
    public async Task<R<bool>> UpdateAssignee([FromRoute] string userId, [FromBody] List<long> taskIdList,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateTaskAssigneeCommand(taskIdList, userId), ct));

    /// <summary>催办（POST /workflow/task/urgeTask；返回通知人数）</summary>
    [HttpPost("urgeTask")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("流程任务", BusinessType.Update, Action = "催办任务", Target = "流程任务")]
    public async Task<R<int>> UrgeTask([FromBody] FlowUrgeTaskBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UrgeFlowTaskCommand(body), ct));

    /// <summary>可退回节点列表（GET /workflow/task/getBackTaskNode/{taskId}/{nowNodeCode}）</summary>
    [HttpGet("getBackTaskNode/{taskId:long}/{nowNodeCode}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<IReadOnlyList<WorkflowNodeVo>>> GetBackTaskNode(long taskId, [FromRoute] string nowNodeCode,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetBackTaskNodesQuery(taskId, nowNodeCode), ct));
}

