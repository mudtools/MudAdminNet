using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Filters;
using MudAdmin.Application.Monitor;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Monitor;

/// <summary>
/// 服务监控控制器（/monitor/server）。
/// 只做只读观测（指标 + 依赖健康），不提供 APM/链路追踪；权限复用 monitor:admin:list。
/// </summary>
[ApiController]
[Route("monitor/server")]
[Authorize]
public sealed class ServerController(IMediator mediator) : ControllerBase
{
    /// <summary>服务节点运行信息（GET /monitor/server/info）</summary>
    [OperLog("服务监控", BusinessType.Query, Action = "查询服务节点", Target = "服务监控")]
    [HttpGet("info")]
    [RequirePermission("monitor:admin:list")]
    public async Task<R<ServerInfoVo>> Info(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetServerInfoQuery(), ct));
}
