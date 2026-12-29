using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Spel;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程 SpEL 表达式控制器（/workflow/spel 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;；权限码与源 @SaCheckPermission 一致；
/// 表达式唯一性与字段约束在 Application/Domain 层。
/// </summary>
[ApiController]
[OperLog("流程spel表达式定义")]
[Route("workflow/spel")]
[Authorize]
public sealed class FlowSpelController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询表达式列表（GET /workflow/spel/list）</summary>
    [OperLog("流程spel表达式定义", BusinessType.Query, Action = "查询表达式列表", Target = "表达式")]
    [HttpGet("list")]
    [RequirePermission("workflow:spel:list")]
    public async Task<R<PageResult<FlowSpelVo>>> List([FromQuery] FlowSpelBo spel, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowSpelPageQuery(page, spel.ComponentName, spel.MethodName,
            spel.MethodParams, spel.ViewSpel, spel.Status, spel.Remark, keyword), ct));

    /// <summary>获取表达式详情（GET /workflow/spel/{id}）</summary>
    [OperLog("流程spel表达式定义", BusinessType.Query, Action = "查询表达式详情", Target = "表达式", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:spel:query")]
    public async Task<R<FlowSpelVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowSpelQuery(id), ct));

    /// <summary>新增表达式（POST /workflow/spel；表达式唯一）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:spel:add")]
    [OperLog("流程spel表达式定义", BusinessType.Insert, Action = "新增表达式", Target = "Spel表达式")]
    public async Task<R<object?>> Add([FromBody] FlowSpelBo body, CancellationToken ct)
    {
        await mediator.Send(new AddFlowSpelCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改表达式（PUT /workflow/spel；表达式唯一，排除自身）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:spel:edit")]
    [OperLog("流程spel表达式定义", BusinessType.Update, Action = "修改表达式", Target = "Spel表达式")]
    public async Task<R<object?>> Edit([FromBody] FlowSpelBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateFlowSpelCommand(body), ct);
        return R.Ok();
    }

    /// <summary>批量删除表达式（DELETE /workflow/spel/{ids}，逗号分隔；逻辑删除）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:spel:remove")]
    [OperLog("流程spel表达式定义", BusinessType.Delete, Action = "删除表达式", Target = "Spel表达式", TargetRouteKey = "ids")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        await mediator.Send(new DeleteFlowSpelCommand(IdListUtils.ParseLongIds(ids)), ct);
        return R.Ok();
    }

}
