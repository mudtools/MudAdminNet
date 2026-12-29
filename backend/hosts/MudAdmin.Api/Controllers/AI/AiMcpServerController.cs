using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.AI;

[ApiController]
[OperLog("MCP 服务")]
[Route("ai/mcp-server")]
[Authorize]
public sealed class AiMcpServerController(IMediator mediator) : ControllerBase
{
    [HttpGet("list")]
    [OperLog("MCP 服务", BusinessType.Query, Action = "查询 MCP 服务列表", Target = "MCP 服务")]
    [RequirePermission("ai:mcp:query")]
    public async Task<R<PageResult<SysAiMcpServerVo>>> List([FromQuery] SysAiMcpServerQueryBo query,
        [FromQuery] PageQuery page, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiMcpServerPageQuery(page, query, keyword), ct));

    [HttpGet("{id:long}")]
    [OperLog("MCP 服务", BusinessType.Query, Action = "查询 MCP 服务详情", Target = "MCP 服务",
        TargetRouteKey = "id")]
    [RequirePermission("ai:mcp:query")]
    public async Task<R<SysAiMcpServerVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiMcpServerQuery(id), ct));

    [HttpPost]
    [OperLog("MCP 服务", BusinessType.Insert, Action = "新增 MCP 服务", Target = "MCP 服务",
        ExcludeParamNames = "headers")]
    [RequirePermission("ai:mcp:add")]
    public async Task<R<object?>> Add([FromBody] SysAiMcpServerBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddSysAiMcpServerCommand(body), ct));

    [HttpPut]
    [OperLog("MCP 服务", BusinessType.Update, Action = "修改 MCP 服务", Target = "MCP 服务",
        ExcludeParamNames = "headers")]
    [RequirePermission("ai:mcp:edit")]
    public async Task<R<object?>> Edit([FromBody] SysAiMcpServerBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysAiMcpServerCommand(body), ct);
        return R.Ok();
    }

    [HttpPost("probe")]
    [OperLog("MCP 服务", BusinessType.Other, Action = "测试 MCP 服务连通性", Target = "MCP 服务",
        ExcludeParamNames = "headers", IsSaveResponseData = false)]
    [RequirePermission("ai:mcp:probe")]
    public async Task<R<SysAiMcpServerProbeVo>> Probe([FromBody] SysAiMcpServerProbeBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new ProbeSysAiMcpServerQuery(body), ct));

    [HttpDelete("{ids}")]
    [OperLog("MCP 服务", BusinessType.Delete, Action = "删除 MCP 服务", Target = "MCP 服务",
        TargetRouteKey = "ids")]
    [RequirePermission("ai:mcp:remove")]
    public async Task<R<object?>> Remove([FromRoute] string ids, [FromBody] SysAiMcpServerDeleteBo body,
        CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        if (body.Versions.Length != idArray.Length)
        {
            throw new ServiceException("MCP 服务主键与版本数量不一致");
        }
        await mediator.Send(new DeleteSysAiMcpServerCommand(idArray, body.Versions), ct);
        return R.Ok();
    }
}
