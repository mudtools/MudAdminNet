using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// AI 用量看板（docs/ai-config-remediation-plan.md §5.3 / P3）：
/// 只读聚合接口，权限沿用 <c>ai:model:list</c>（谁能看模型清单，谁就能看模型用量，
/// 不另建 <c>ai:usage:*</c> 权限码——避免只授了查看权却看不到用量这类孤儿权限问题）。
/// </summary>
[ApiController]
[Route("ai/usage")]
[Authorize]
public sealed class AiUsageController(IMediator mediator) : ControllerBase
{
    /// <summary>用量总览（GET /ai/usage/overview?days=7；窗口夹在 [1, 90]）</summary>
    [OperLog("AI 用量", BusinessType.Other, Action = "查询用量总览", Target = "AI 用量")]
    [HttpGet("overview")]
    [RequirePermission("ai:model:list")]
    public async Task<R<AiUsageOverview>> Overview([FromQuery] int days, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiUsageOverviewQuery(days), ct));
}
