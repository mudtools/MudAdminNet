using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Automation;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Api.Controllers.AI;

/// <summary>
/// AI 自动任务（业务化任务定义层，docs/需求说明-05-AI.md FR-17.16）：
/// 面向普通业务用户的结构化创建/编辑/启停/立即运行/删除与表单元数据；
/// 底层经 Mediator 编排既有自定义任务命令（执行器固定 aiAgentRun），不跨模块直写表。
/// 所有按 jobId 的操作服务端校验执行器归属与创建者本人（超管除外），越权按不存在处理。
/// </summary>
[ApiController]
[OperLog("AI 自动任务")]
[Route("ai/auto-task")]
[Authorize]
public sealed class AiAutoTaskController(IMediator mediator) : ControllerBase
{
    /// <summary>任务定义列表（GET /ai/auto-task/list）：含计划结构、运行态与最近一次运行摘要</summary>
    [OperLog("AI 自动任务", BusinessType.Query, Action = "查询自动任务列表", Target = "AI 自动任务",
        IsSaveResponseData = false)]
    [HttpGet("list")]
    [RequirePermission("ai:auto-task:list")]
    public async Task<R<IReadOnlyList<AiAutoTaskDto>>> List(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiAutoTaskListQuery(), ct));

    /// <summary>表单与筛选元数据（GET /ai/auto-task/options）：总开关、默认值/上限、当前用户、智能体与可写工具候选</summary>
    [OperLog("AI 自动任务", BusinessType.Query, Action = "查询自动任务选项", Target = "AI 自动任务",
        IsSaveResponseData = false)]
    [HttpGet("options")]
    [RequirePermission("ai:auto-task:list")]
    public async Task<R<AiAutoTaskOptionsDto>> Options(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiAutoTaskOptionsQuery(), ct));

    /// <summary>执行计划换算与未来触发预览（POST /ai/auto-task/preview）</summary>
    [OperLog("AI 自动任务", BusinessType.Query, Action = "预览执行计划", Target = "AI 自动任务",
        IsSaveResponseData = false)]
    [HttpPost("preview")]
    [RequirePermission("ai:auto-task:list")]
    public async Task<R<AiAutoTaskSchedulePreviewDto>> Preview([FromBody] AiAutoTaskScheduleBo? schedule,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new PreviewAiAutoTaskScheduleQuery(schedule), ct));

    /// <summary>接收人检索（GET /ai/auto-task/recipients?keyword=）：仅启用用户，最小字段，最多 20 条</summary>
    [OperLog("AI 自动任务", BusinessType.Query, Action = "检索自动任务接收人", Target = "AI 自动任务",
        IsSaveResponseData = false)]
    [HttpGet("recipients")]
    [RequirePermission("ai:auto-task:manage")]
    public async Task<R<IReadOnlyList<AiAutoTaskRecipientOption>>> Recipients([FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new SearchAiAutoTaskRecipientsQuery(keyword), ct));

    /// <summary>新建自动任务（POST /ai/auto-task）</summary>
    [OperLog("AI 自动任务", BusinessType.Insert, Action = "新增自动任务", Target = "AI 自动任务")]
    [HttpPost]
    [RequirePermission("ai:auto-task:manage")]
    public async Task<R<string>> Create([FromBody] AiAutoTaskBo body, CancellationToken ct)
    {
        try
        {
            return R.Ok(await mediator.Send(new CreateAiAutoTaskCommand(body), ct));
        }
        catch (DomainException ex)
        {
            return R.Fail<string>(ex.Message);
        }
    }

    /// <summary>修改自动任务（PUT /ai/auto-task/{jobId}）</summary>
    [OperLog("AI 自动任务", BusinessType.Update, Action = "修改自动任务", Target = "AI 自动任务",
        TargetRouteKey = "jobId")]
    [HttpPut("{jobId}")]
    [RequirePermission("ai:auto-task:manage")]
    public async Task<R<bool>> Update([FromRoute] string jobId, [FromBody] AiAutoTaskBo body, CancellationToken ct)
    {
        try
        {
            return R.Ok(await mediator.Send(new UpdateAiAutoTaskCommand(jobId, body), ct));
        }
        catch (DomainException ex)
        {
            return R.Fail<bool>(ex.Message);
        }
    }

    /// <summary>暂停自动任务（POST /ai/auto-task/{jobId}/pause）</summary>
    [OperLog("AI 自动任务", BusinessType.Update, Action = "暂停自动任务", Target = "AI 自动任务",
        TargetRouteKey = "jobId")]
    [HttpPost("{jobId}/pause")]
    [RequirePermission("ai:auto-task:manage")]
    public async Task<R<bool>> Pause([FromRoute] string jobId, CancellationToken ct)
    {
        try
        {
            return R.Ok(await mediator.Send(new PauseAiAutoTaskCommand(jobId), ct));
        }
        catch (DomainException ex)
        {
            return R.Fail<bool>(ex.Message);
        }
    }

    /// <summary>恢复自动任务（POST /ai/auto-task/{jobId}/resume）</summary>
    [OperLog("AI 自动任务", BusinessType.Update, Action = "恢复自动任务", Target = "AI 自动任务",
        TargetRouteKey = "jobId")]
    [HttpPost("{jobId}/resume")]
    [RequirePermission("ai:auto-task:manage")]
    public async Task<R<bool>> Resume([FromRoute] string jobId, CancellationToken ct)
    {
        try
        {
            return R.Ok(await mediator.Send(new ResumeAiAutoTaskCommand(jobId), ct));
        }
        catch (DomainException ex)
        {
            return R.Fail<bool>(ex.Message);
        }
    }

    /// <summary>立即运行自动任务（POST /ai/auto-task/{jobId}/trigger）</summary>
    [OperLog("AI 自动任务", BusinessType.Other, Action = "立即运行自动任务", Target = "AI 自动任务",
        TargetRouteKey = "jobId")]
    [HttpPost("{jobId}/trigger")]
    [RequirePermission("ai:auto-task:manage")]
    public async Task<R<bool>> Trigger([FromRoute] string jobId, CancellationToken ct)
    {
        try
        {
            return R.Ok(await mediator.Send(new TriggerAiAutoTaskCommand(jobId), ct));
        }
        catch (DomainException ex)
        {
            return R.Fail<bool>(ex.Message);
        }
    }

    /// <summary>删除自动任务定义（DELETE /ai/auto-task/{jobId}；历史运行记录保留）</summary>
    [OperLog("AI 自动任务", BusinessType.Delete, Action = "删除自动任务", Target = "AI 自动任务",
        TargetRouteKey = "jobId")]
    [HttpDelete("{jobId}")]
    [RequirePermission("ai:auto-task:manage")]
    public async Task<R<bool>> Remove([FromRoute] string jobId, CancellationToken ct)
    {
        try
        {
            return R.Ok(await mediator.Send(new DeleteAiAutoTaskCommand(jobId), ct));
        }
        catch (DomainException ex)
        {
            return R.Fail<bool>(ex.Message);
        }
    }
}
