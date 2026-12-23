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
    /// <summary>
    /// 用量总览（GET /ai/usage/overview?days=7&amp;dimension=model&amp;userId=&amp;deptId=；窗口夹在 [1, 90]）。
    /// dimension：model（默认）/ user / dept。
    /// </summary>
    [OperLog("AI 用量", BusinessType.Query, Action = "查询用量总览", Target = "AI 用量")]
    [HttpGet("overview")]
    [RequirePermission("ai:usage:list")]
    public async Task<R<AiUsageOverview>> Overview(
        [FromQuery] int days,
        [FromQuery] string? dimension,
        [FromQuery] long? userId,
        [FromQuery] long? deptId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiUsageOverviewQuery(days, dimension, userId, deptId), ct));

    /// <summary>
    /// 用量明细（GET /ai/usage/records?days=7&amp;modelKey=&amp;scene=&amp;userId=&amp;deptId=&amp;pageNum=1&amp;pageSize=20；窗口夹在 [1, 90]）。
    /// 模型维度下钻传 modelKey，用户 / 部门维度下钻传主键。
    /// </summary>
    [OperLog("AI 用量", BusinessType.Query, Action = "查询用量明细", Target = "AI 用量", IsSaveResponseData = false)]
    [HttpGet("records")]
    [RequirePermission("ai:usage:list")]
    public async Task<R<PageResult<AiUsageRecord>>> Records(
        [FromQuery] int days,
        [FromQuery] string? modelKey,
        [FromQuery] string? scene,
        [FromQuery] long? userId,
        [FromQuery] long? deptId,
        [FromQuery] int pageNum = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => R.Ok(await mediator.Send(
            new GetAiUsageRecordsQuery(days, modelKey, scene, userId, deptId, pageNum, pageSize), ct));

    /// <summary>
    /// 回答反馈总览（GET /ai/feedback/overview?days=7；窗口夹在 [1, 90]）：
    /// 助手轮次总数、已评价数与好/差占比，供「回答反馈」页签的指标卡使用。
    /// </summary>
    [OperLog("AI 用量", BusinessType.Query, Action = "查询回答反馈总览", Target = "AI 用量")]
    [HttpGet("/ai/feedback/overview")]
    [RequirePermission("ai:usage:list")]
    public async Task<R<AiFeedbackOverview>> FeedbackOverview([FromQuery] int days = 7,
        CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiFeedbackOverviewQuery(days), ct));

    /// <summary>
    /// 回答反馈明细（GET /ai/feedback/list；默认最近 30 天、按反馈时间倒序分页）：
    /// 只返回已评价的助手轮次，摘要服务端截断，不提供打开他人会话正文的入口。
    /// </summary>
    [OperLog("AI 用量", BusinessType.Query, Action = "查询回答反馈明细", Target = "AI 用量",
        IsSaveResponseData = false)]
    [HttpGet("/ai/feedback/list")]
    [RequirePermission("ai:usage:list")]
    public async Task<R<PageResult<AiFeedbackRecordItem>>> FeedbackList(
        [FromQuery] DateTime? beginTime,
        [FromQuery] DateTime? endTime,
        [FromQuery] string? rating,
        [FromQuery] string? modelKey,
        [FromQuery] long? agentId,
        [FromQuery] string? reasonTag,
        [FromQuery] int days = 30,
        [FromQuery] int pageNum = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiFeedbackListQuery(beginTime, endTime, rating, modelKey, agentId,
            reasonTag, days, pageNum, pageSize), ct));
}
