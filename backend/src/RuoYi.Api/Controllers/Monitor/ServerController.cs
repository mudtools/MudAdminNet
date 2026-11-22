using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Api.Contracts.Dtos.Monitor;
using RuoYi.Api.Filters;
using RuoYi.Application.Monitor;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Controllers.Monitor;

/// <summary>
/// 服务监控控制器（/monitor/server）：替代 Java 时代 monitor-admin 侧车 iframe。
/// 只做只读观测（指标 + 依赖健康），不提供 APM/链路追踪；权限复用 monitor:admin:list。
/// </summary>
[ApiController]
[Route("monitor/server")]
[Authorize]
public sealed class ServerController(IMediator mediator) : ControllerBase
{
    /// <summary>服务节点运行信息（GET /monitor/server/info）</summary>
    [HttpGet("info")]
    [RequirePermission("monitor:admin:list")]
    public async Task<R<ServerInfoVo>> Info(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetServerInfoQuery(), ct));
}
