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
/// AI 额度控制器：按「策略（数值模板）+ 绑定（主体 × 模型）」治理每日调用次数与 token 双上限。
/// 额度是全局治理配置，不做行级数据隔离；写操作受 <c>ai:quota:edit</c> 约束，
/// 读取（列表/详情/策略/试算）受 <c>ai:quota:list</c> 约束。
/// </summary>
[ApiController]
[OperLog("AI 额度配置")]
[Route("ai/quota")]
[Authorize]
public sealed class AiQuotaController(IMediator mediator, ICurrentUser currentUser) : ControllerBase
{
    /// <summary>我的额度（GET /ai/quota/my?modelKey=...）：当前会话角色与部门下的生效上限与今日已用量。</summary>
    [OperLog("AI 额度配置", BusinessType.Query, Action = "查询我的额度", Target = "AI 额度", IsSaveResponseData = false)]
    [HttpGet("my")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("ai:chat:use")]
    public async Task<R<AiMyQuotaVo>> My([FromQuery] string modelKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            throw new ServiceException("请先指定要查询的模型");
        }

        var loginUser = currentUser.LoginUser ?? throw new ServiceException("未获取到当前登录用户");
        var userId = loginUser.UserId ?? throw new ServiceException("未获取到当前登录用户");
        var roleIds = loginUser.Roles.Select(role => role.RoleId).Distinct().ToArray();
        return R.Ok(await mediator.Send(
            new GetMyAiQuotaQuery(userId, loginUser.DeptId, roleIds, modelKey.Trim()), ct));
    }

    /// <summary>额度试算（GET /ai/quota/effective）：指定用户 + 模型的生效额度与来源链路。</summary>
    [OperLog("AI 额度配置", BusinessType.Query, Action = "额度试算", Target = "AI 额度", IsSaveResponseData = false)]
    [HttpGet("effective")]
    [RequirePermission("ai:quota:list")]
    public async Task<R<AiQuotaEffectiveVo>> Effective([FromQuery] long userId, [FromQuery] string modelKey,
        CancellationToken ct)
    {
        if (userId <= 0)
        {
            throw new ServiceException("请先选择要试算的用户");
        }

        if (string.IsNullOrWhiteSpace(modelKey))
        {
            throw new ServiceException("请先选择要试算的模型");
        }

        return R.Ok(await mediator.Send(new GetAiQuotaEffectiveQuery(userId, modelKey.Trim()), ct));
    }

    /// <summary>分页查询额度绑定（GET /ai/quota/page）</summary>
    [OperLog("AI 额度配置", BusinessType.Query, Action = "查询额度绑定", Target = "AI 额度", IsSaveResponseData = false)]
    [HttpGet("page")]
    [RequirePermission("ai:quota:list")]
    public async Task<R<PageResult<AiQuotaAssignmentVo>>> Page([FromQuery] AiQuotaQueryFilter query,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiQuotaPageQuery(query), ct));

    /// <summary>额度绑定详情（GET /ai/quota/{id}）</summary>
    [OperLog("AI 额度配置", BusinessType.Query, Action = "查询额度绑定详情", Target = "AI 额度", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("ai:quota:list")]
    public async Task<R<AiQuotaAssignmentVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiQuotaQuery(id), ct));

    /// <summary>新增额度绑定（POST /ai/quota；同主体同模型唯一）</summary>
    [HttpPost]
    [OperLog("AI 额度配置", BusinessType.Insert, Action = "新增额度绑定", Target = "AI 额度")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> Add([FromBody] AiQuotaAssignmentBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateAiQuotaAssignmentCommand(body), ct));

    /// <summary>批量绑定（POST /ai/quota/batch；返回新增/跳过/覆盖三类计数）</summary>
    [HttpPost("batch")]
    [OperLog("AI 额度配置", BusinessType.Insert, Action = "批量绑定额度", Target = "AI 额度")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<AiQuotaBatchResultVo>> Batch([FromBody] AiQuotaAssignmentBatchBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new BatchAiQuotaAssignmentCommand(body), ct));

    /// <summary>修改额度绑定（PUT /ai/quota；只允许换策略）</summary>
    [HttpPut]
    [OperLog("AI 额度配置", BusinessType.Update, Action = "修改额度绑定", Target = "AI 额度")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> Edit([FromBody] AiQuotaAssignmentUpdateBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateAiQuotaAssignmentCommand(body), ct);
        return R.Ok();
    }

    /// <summary>批量解绑（DELETE /ai/quota/{ids}，逗号分隔）</summary>
    [HttpDelete("{ids}")]
    [OperLog("AI 额度配置", BusinessType.Delete, Action = "解绑额度", Target = "AI 额度", TargetRouteKey = "ids")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        await mediator.Send(new DeleteAiQuotaAssignmentCommand(idArray), ct);
        return R.Ok();
    }

    /// <summary>策略分页（GET /ai/quota/policy/page；含被引用数量）</summary>
    [OperLog("AI 额度策略", BusinessType.Query, Action = "查询额度策略", Target = "AI 额度策略",
        IsSaveResponseData = false)]
    [HttpGet("policy/page")]
    [RequirePermission("ai:quota:list")]
    public async Task<R<PageResult<AiQuotaPolicyVo>>> PolicyPage([FromQuery] AiQuotaPolicyQueryFilter query,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiQuotaPolicyPageQuery(query), ct));

    /// <summary>策略下拉（GET /ai/quota/policy/options）</summary>
    [OperLog("AI 额度策略", BusinessType.Query, Action = "查询额度策略下拉", Target = "AI 额度策略",
        IsSaveResponseData = false)]
    [HttpGet("policy/options")]
    [RequirePermission("ai:quota:list")]
    public async Task<R<IReadOnlyList<AiQuotaPolicyOptionVo>>> PolicyOptions(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiQuotaPolicyOptionsQuery(), ct));

    /// <summary>策略详情（GET /ai/quota/policy/{id}）</summary>
    [OperLog("AI 额度策略", BusinessType.Query, Action = "查询额度策略详情", Target = "AI 额度策略",
        TargetRouteKey = "id")]
    [HttpGet("policy/{id:long}")]
    [RequirePermission("ai:quota:list")]
    public async Task<R<AiQuotaPolicyVo?>> PolicyInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiQuotaPolicyQuery(id), ct));

    /// <summary>新增策略（POST /ai/quota/policy；名称唯一）</summary>
    [HttpPost("policy")]
    [OperLog("AI 额度策略", BusinessType.Insert, Action = "新增额度策略", Target = "AI 额度策略")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> PolicyAdd([FromBody] AiQuotaPolicyBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateAiQuotaPolicyCommand(body), ct));

    /// <summary>修改策略（PUT /ai/quota/policy；改值对全部引用绑定生效）</summary>
    [HttpPut("policy")]
    [OperLog("AI 额度策略", BusinessType.Update, Action = "修改额度策略", Target = "AI 额度策略")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> PolicyEdit([FromBody] AiQuotaPolicyBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateAiQuotaPolicyCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除策略（DELETE /ai/quota/policy/{ids}；被引用时拒绝）</summary>
    [HttpDelete("policy/{ids}")]
    [OperLog("AI 额度策略", BusinessType.Delete, Action = "删除额度策略", Target = "AI 额度策略",
        TargetRouteKey = "ids")]
    [RequirePermission("ai:quota:edit")]
    public async Task<R<object?>> PolicyRemove([FromRoute] string ids, CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        await mediator.Send(new DeleteAiQuotaPolicyCommand(idArray), ct);
        return R.Ok();
    }
}
