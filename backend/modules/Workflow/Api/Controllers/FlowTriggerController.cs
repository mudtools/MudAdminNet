using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程触发器控制器（/workflow/triggers）：Webhook/定时/事件触发器的配置与执行记录。
/// 回调入口不在本控制器（见 <see cref="WorkflowWebhookController"/>，匿名 + 签名校验）。
/// </summary>
[ApiController]
[OperLog("流程触发器")]
[Route("workflow/triggers")]
[Authorize]
public sealed class FlowTriggerController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询触发器（GET /workflow/triggers/list）</summary>
    [OperLog("流程触发器", BusinessType.Query, Action = "查询触发器列表", Target = "触发器")]
    [HttpGet("list")]
    [RequirePermission("workflow:trigger:list")]
    public async Task<R<PageResult<FlowTriggerVo>>> List([FromQuery] PageQuery page,
        [FromQuery] string? keyword, [FromQuery] string? sourceType, [FromQuery] int? enabled,
        [FromQuery] long? definitionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowTriggerPageQuery(page, keyword, sourceType, enabled, definitionId), ct));

    /// <summary>获取触发器详情（GET /workflow/triggers/{id}；密钥不回显）</summary>
    [OperLog("流程触发器", BusinessType.Query, Action = "查询触发器详情", Target = "触发器", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:trigger:query")]
    public async Task<R<FlowTriggerVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowTriggerQuery(id), ct));

    /// <summary>新增触发器（POST /workflow/triggers；编码唯一）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:trigger:add")]
    [OperLog("流程触发器", BusinessType.Insert, Action = "新增触发器", Target = "触发器")]
    public async Task<R<object?>> Add([FromBody] FlowTriggerBo body, CancellationToken ct)
    {
        await mediator.Send(new AddFlowTriggerCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改触发器（PUT /workflow/triggers；密钥留空保持原值）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:trigger:edit")]
    [OperLog("流程触发器", BusinessType.Update, Action = "修改触发器", Target = "触发器")]
    public async Task<R<object?>> Edit([FromBody] FlowTriggerBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateFlowTriggerCommand(body), ct);
        return R.Ok();
    }

    /// <summary>批量删除触发器（DELETE /workflow/triggers/{ids}；逻辑删除，记录保留）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:trigger:remove")]
    [OperLog("流程触发器", BusinessType.Delete, Action = "删除触发器", Target = "触发器", TargetRouteKey = "ids")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        await mediator.Send(new DeleteFlowTriggerCommand(IdListUtils.ParseLongIds(ids)), ct);
        return R.Ok();
    }

    /// <summary>分页查询触发记录（GET /workflow/triggers/{id}/records）</summary>
    [OperLog("流程触发器", BusinessType.Query, Action = "查询触发记录", Target = "触发器", TargetRouteKey = "id")]
    [HttpGet("{id:long}/records")]
    [RequirePermission("workflow:trigger:records")]
    public async Task<R<PageResult<FlowTriggerRecordVo>>> Records(long id, [FromQuery] PageQuery page,
        [FromQuery] string? status, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowTriggerRecordPageQuery(page, id, status), ct));
}
