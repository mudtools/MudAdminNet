using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// AI 额度配置控制器：按「目标（用户/部门）× 模型」声明每日调用次数与 token 双上限。
/// 额度是全局治理配置，不做行级数据隔离；写操作受 <c>ai:quota:edit</c> 约束，
/// 读取（列表/详情）受 <c>ai:quota:list</c> 约束。
/// </summary>
[ApiController]
[OperLog("AI 额度配置")]
[Route("ai/quota")]
[Authorize]
public sealed class AiQuotaController(IMediator mediator, ICurrentUser currentUser) : ControllerBase
{
    /// <summary>我的额度（GET /ai/quota/my?modelKey=...）：当前会话绑定模型下的生效上限与今日已用量。</summary>
    [OperLog("AI 额度配置", BusinessType.Query, Action = "查询我的额度", Target = "AI 额度", IsSaveResponseData = false)]
    [HttpGet("my")]
    [RequirePermission("ai:chat:use")]
    public async Task<R<AiMyQuotaVo>> My([FromQuery] string modelKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            throw new ServiceException("请先指定要查询的模型");
        }

        var userId = currentUser.UserId ?? throw new ServiceException("未获取到当前登录用户");
        return R.Ok(await mediator.Send(new GetMyAiQuotaQuery(userId, currentUser.DeptId, modelKey.Trim()), ct));
    }

    /// <summary>分页查询额度配置（GET /ai/quota/page）</summary>
    [OperLog("AI 额度配置", BusinessType.Query, Action = "查询额度配置", Target = "AI 额度", IsSaveResponseData = false)]
    [HttpGet("page")]
    [RequirePermission("ai:quota:list")]
    public async Task<R<PageResult<AiQuotaVo>>> Page([FromQuery] AiQuotaQueryFilter query, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiQuotaPageQuery(query), ct));

    /// <summary>额度配置详情（GET /ai/quota/{id}）</summary>
    [OperLog("AI 额度配置", BusinessType.Query, Action = "查询额度详情", Target = "AI 额度", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("ai:quota:list")]
    public async Task<R<AiQuotaVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiQuotaQuery(id), ct));

    /// <summary>新增额度配置（POST /ai/quota；同目标同模型唯一）</summary>
    [HttpPost]
    [OperLog("AI 额度配置", BusinessType.Insert, Action = "新增额度配置", Target = "AI 额度")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> Add([FromBody] AiQuotaBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateAiQuotaCommand(body), ct));

    /// <summary>修改额度配置（PUT /ai/quota）</summary>
    [HttpPut]
    [OperLog("AI 额度配置", BusinessType.Update, Action = "修改额度配置", Target = "AI 额度")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> Edit([FromBody] AiQuotaBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateAiQuotaCommand(body), ct);
        return R.Ok();
    }

    /// <summary>批量删除额度配置（DELETE /ai/quota/{ids}，逗号分隔）</summary>
    [HttpDelete("{ids}")]
    [OperLog("AI 额度配置", BusinessType.Delete, Action = "删除额度配置", Target = "AI 额度", TargetRouteKey = "ids")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        await mediator.Send(new DeleteAiQuotaCommand(idArray), ct);
        return R.Ok();
    }
}
