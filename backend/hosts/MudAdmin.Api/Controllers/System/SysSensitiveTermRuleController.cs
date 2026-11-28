using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 业务敏感词规则管理（/system/sensitive-term）。规则只停用不删除；
/// 新增/修改后立即失效本实例规则快照，集群其它实例最多 5 秒生效。
/// 本路径被脱敏中间件整体跳过：管理端需要看到规则原文，访问由权限码控制。
/// </summary>
[ApiController]
[OperLog("敏感词规则")]
[Route("system/sensitive-term")]
[Authorize]
public sealed class SysSensitiveTermRuleController(
    IMediator mediator,
    ISensitiveTermRuleSetProvider ruleSetProvider,
    SensitiveTermRuleCache ruleCache,
    TimeProvider timeProvider) : ControllerBase
{
    /// <summary>分页查询规则列表</summary>
    [OperLog("敏感词规则", BusinessType.Query, Action = "查询敏感词规则", Target = "敏感词规则")]
    [HttpGet("list")]
    [RequirePermission("system:sensitiveTerm:list")]
    public async Task<R<PageResult<SysSensitiveTermRuleVo>>> List(
        [FromQuery] string? term,
        [FromQuery] string? alias,
        [FromQuery] bool? enabled,
        [FromQuery] string? keyword,
        [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysSensitiveTermRulePageQuery(page, term, alias, enabled, keyword), ct));

    /// <summary>规则详情</summary>
    [OperLog("敏感词规则", BusinessType.Query, Action = "查询敏感词规则详情", Target = "敏感词规则",
        TargetRouteKey = "ruleId")]
    [HttpGet("{ruleId:long}")]
    [RequirePermission("system:sensitiveTerm:query")]
    public async Task<R<SysSensitiveTermRuleVo?>> GetInfo(long ruleId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysSensitiveTermRuleQuery(ruleId), ct));

    /// <summary>新增规则</summary>
    [HttpPost]
    [RequirePermission("system:sensitiveTerm:add")]
    [OperLog("敏感词规则", BusinessType.Insert, Action = "新增敏感词规则", Target = "敏感词规则")]
    public async Task<R<object?>> Add([FromBody] SysSensitiveTermRuleBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysSensitiveTermRuleCommand(body), ct);
        ruleCache.Invalidate();
        return R.Ok();
    }

    /// <summary>修改规则（含启停切换；版本必传，强 CAS）</summary>
    [HttpPut]
    [RequirePermission("system:sensitiveTerm:edit")]
    [OperLog("敏感词规则", BusinessType.Update, Action = "修改敏感词规则", Target = "敏感词规则")]
    public async Task<R<object?>> Edit([FromBody] SysSensitiveTermRuleBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysSensitiveTermRuleCommand(body), ct);
        ruleCache.Invalidate();
        return R.Ok();
    }

    /// <summary>脱敏效果预览：按当前生效规则（忽略豁免，模拟普通用户）替换文本中的术语。</summary>
    [HttpPost("preview")]
    [RequirePermission("system:sensitiveTerm:list")]
    [OperLog("敏感词规则", BusinessType.Other, Action = "预览脱敏效果", Target = "敏感词规则",
        IsSaveResponseData = false)]
    public async Task<R<string>> Preview([FromBody] SysSensitiveTermPreviewBo body, CancellationToken ct)
    {
        var ruleSet = await ruleSetProvider.GetAsync(ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var matcher = TermAliasMatcher.Create(ruleSet.AllRules
            .Where(rule => rule.IsEffectiveAt(now))
            .Select(static rule => (rule.Term, rule.Alias)));
        return R.Ok(matcher.Replace(body.Text ?? string.Empty));
    }
}
