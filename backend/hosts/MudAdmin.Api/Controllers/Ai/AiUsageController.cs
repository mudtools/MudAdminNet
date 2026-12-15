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
/// AI 用量看板：只读聚合接口，权限码 <c>ai:usage:list</c>。
/// 与 <c>ai:model:*</c> 分离——授予运营岗查看用量时，不同时授予模型凭据（apiKey）编辑能力。
/// </summary>
[ApiController]
[Route("ai/usage")]
[Authorize]
public sealed class AiUsageController(IMediator mediator) : ControllerBase
{
    /// <summary>用量总览（GET /ai/usage/overview?days=7；窗口夹在 [1, 90]）</summary>
    [OperLog("AI 用量", BusinessType.Query, Action = "查询用量总览", Target = "AI 用量")]
    [HttpGet("overview")]
    [RequirePermission("ai:usage:list")]
    public async Task<R<AiUsageOverview>> Overview([FromQuery] int days, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiUsageOverviewQuery(days), ct));

    /// <summary>用量明细（GET /ai/usage/records?days=7&amp;modelKey=...&amp;scene=chat&amp;pageNum=1&amp;pageSize=20；窗口夹在 [1, 90]）</summary>
    [OperLog("AI 用量", BusinessType.Query, Action = "查询用量明细", Target = "AI 用量", IsSaveResponseData = false)]
    [HttpGet("records")]
    [RequirePermission("ai:usage:list")]
    public async Task<R<PageResult<AiUsageRecord>>> Records([FromQuery] int days, [FromQuery] string modelKey,
        [FromQuery] string? scene, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiUsageRecordsQuery(days, modelKey, scene, pageNum, pageSize), ct));
}
