using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程连接器控制器（/workflow/connectors）：自动化节点出站 HTTP 调用的受控配置。
/// 连接器只保存配置；实际调用发生在流程自动化执行期，测试入口用于配置后自检。
/// </summary>
[ApiController]
[OperLog("流程连接器")]
[Route("workflow/connectors")]
[Authorize]
public sealed class FlowConnectorController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询连接器（GET /workflow/connectors/list；密钥不回显）</summary>
    [OperLog("流程连接器", BusinessType.Query, Action = "查询连接器列表", Target = "连接器")]
    [HttpGet("list")]
    [RequirePermission("workflow:connector:list")]
    public async Task<R<PageResult<FlowConnectorVo>>> List([FromQuery] PageQuery page,
        [FromQuery] string? keyword, [FromQuery] int? enabled, [FromQuery] string? credentialType,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowConnectorPageQuery(page, keyword, enabled, credentialType), ct));

    /// <summary>启用中的连接器选项（GET /workflow/connectors/options；设计器引用）</summary>
    [OperLog("流程连接器", BusinessType.Query, Action = "查询连接器选项", Target = "连接器")]
    [HttpGet("options")]
    [RequirePermission("workflow:connector:list")]
    public async Task<R<IReadOnlyList<FlowConnectorOptionVo>>> Options(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowConnectorOptionsQuery(), ct));

    /// <summary>获取连接器详情（GET /workflow/connectors/{id}）</summary>
    [OperLog("流程连接器", BusinessType.Query, Action = "查询连接器详情", Target = "连接器", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:connector:query")]
    public async Task<R<FlowConnectorVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowConnectorQuery(id), ct));

    /// <summary>新增连接器（POST /workflow/connectors；编码唯一）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:connector:add")]
    [OperLog("流程连接器", BusinessType.Insert, Action = "新增连接器", Target = "连接器")]
    public async Task<R<object?>> Add([FromBody] FlowConnectorBo body, CancellationToken ct)
    {
        await mediator.Send(new AddFlowConnectorCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改连接器（PUT /workflow/connectors；同类型密钥留空保留，切换类型必须重输）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:connector:edit")]
    [OperLog("流程连接器", BusinessType.Update, Action = "修改连接器", Target = "连接器")]
    public async Task<R<object?>> Edit([FromBody] FlowConnectorBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateFlowConnectorCommand(body), ct);
        return R.Ok();
    }

    /// <summary>批量删除连接器（DELETE /workflow/connectors/{ids}；逻辑删除）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:connector:remove")]
    [OperLog("流程连接器", BusinessType.Delete, Action = "删除连接器", Target = "连接器", TargetRouteKey = "ids")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        await mediator.Send(new DeleteFlowConnectorCommand(IdListUtils.ParseLongIds(ids)), ct);
        return R.Ok();
    }

    /// <summary>连接器连通性测试（POST /workflow/connectors/{id}/test；失败原因以结果返回）</summary>
    [HttpPost("{id:long}/test")]
    [RepeatSubmit]
    [RequirePermission("workflow:connector:test")]
    [OperLog("流程连接器", BusinessType.Other, Action = "测试连接器", Target = "连接器", TargetRouteKey = "id")]
    public async Task<R<FlowConnectorTestVo>> Test(long id, [FromBody] FlowConnectorTestBo? body, CancellationToken ct)
        => R.Ok(await mediator.Send(new TestFlowConnectorCommand(id, body ?? new FlowConnectorTestBo()), ct));
}
