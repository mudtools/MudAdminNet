using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 手动触发提案执行器（C1）：确认后按「执行器名」或「JobKey + 分组」触发一次。
/// 调度适配器缺失时返回可读错误，不写半成品。
/// </summary>
public sealed class SchedulingTriggerActionExecutor(IJobScheduler? scheduler) : IAiToolActionExecutor
{
    /// <inheritdoc />
    public string ToolKey => AiToolKeys.Business(AiSchedulingToolNames.ProposeTriggerJob);

    /// <inheritdoc />
    public async Task<AiToolActionResult> ExecuteAsync(string payloadJson, CancellationToken ct = default)
    {
        var payload = SchedulingActionPayload.DeserializeTrigger(payloadJson)
                      ?? throw new ServiceException("提案内容已损坏，请重新生成");
        if (scheduler is null)
        {
            return new AiToolActionResult(false, "调度能力未装配，无法触发任务");
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(payload.JobKey))
            {
                await scheduler.TriggerByKeyAsync(payload.JobKey, SchedulingActionGroups.Resolve(payload.Group),
                    payload.JobParams, payload.WfContext, ct);
            }
            else if (!string.IsNullOrWhiteSpace(payload.ExecutorName))
            {
                await scheduler.TriggerAsync(payload.ExecutorName, payload.JobParams, payload.WfContext, ct);
            }
            else
            {
                return new AiToolActionResult(false, "提案缺少寻址信息（执行器名或任务标识）");
            }
        }
        catch (KeyNotFoundException ex)
        {
            return new AiToolActionResult(false, ex.Message);
        }

        return new AiToolActionResult(true,
            $"已触发任务：{payload.JobKey ?? payload.ExecutorName}（本次执行结果见调度日志）");
    }
}

/// <summary>
/// 暂停提案执行器（C2）：自定义任务改定义并交给执行端收敛；系统任务直接暂停调度器内的 JobDetail。
/// </summary>
public sealed class SchedulingPauseActionExecutor(
    ISysJobRepository repository,
    IMediator mediator,
    IJobScheduler? scheduler) : IAiToolActionExecutor
{
    /// <inheritdoc />
    public string ToolKey => AiToolKeys.Business(AiSchedulingToolNames.ProposePauseJob);

    /// <inheritdoc />
    public Task<AiToolActionResult> ExecuteAsync(string payloadJson, CancellationToken ct = default)
        => SchedulingTargetAction.ExecuteAsync(payloadJson, isPause: true, repository, mediator, scheduler, ct);
}

/// <summary>
/// 恢复提案执行器（C2）：与暂停共用同一套解析逻辑，只切换动作方向。
/// </summary>
public sealed class SchedulingResumeActionExecutor(
    ISysJobRepository repository,
    IMediator mediator,
    IJobScheduler? scheduler) : IAiToolActionExecutor
{
    /// <inheritdoc />
    public string ToolKey => AiToolKeys.Business(AiSchedulingToolNames.ProposeResumeJob);

    /// <inheritdoc />
    public Task<AiToolActionResult> ExecuteAsync(string payloadJson, CancellationToken ct = default)
        => SchedulingTargetAction.ExecuteAsync(payloadJson, isPause: false, repository, mediator, scheduler, ct);
}

/// <summary>暂停/恢复共用解析：优先按自定义任务定义处理，其次回落调度器运行态。</summary>
internal static class SchedulingTargetAction
{
    public static async Task<AiToolActionResult> ExecuteAsync(string payloadJson, bool isPause,
        ISysJobRepository repository, IMediator mediator, IJobScheduler? scheduler, CancellationToken ct)
    {
        var payload = SchedulingActionPayload.DeserializeTarget(payloadJson)
                      ?? throw new ServiceException("提案内容已损坏，请重新生成");
        var jobKey = payload.JobKey ?? payload.ExecutorName;
        if (string.IsNullOrWhiteSpace(jobKey))
        {
            return new AiToolActionResult(false, "提案缺少寻址信息（执行器名或任务标识）");
        }

        var definition = await repository.GetByKeyAsync(jobKey, ct);
        if (definition is not null)
        {
            _ = isPause
                ? await mediator.Send(new PauseSysJobCommand(definition.JobId), ct)
                : await mediator.Send(new ResumeSysJobCommand(definition.JobId), ct);
            return new AiToolActionResult(true,
                $"{(isPause ? "暂停" : "恢复")}指令已下发：{definition.JobName}（执行端将在一个同步周期内收敛）");
        }

        if (scheduler is null)
        {
            return new AiToolActionResult(false, "调度能力未装配，无法操作任务");
        }

        try
        {
            var group = SchedulingActionGroups.Resolve(payload.Group);
            if (isPause)
            {
                // 分组缺省与预检同口径（mudadmin），避免空分组在 Quartz 中寻址失败
                await scheduler.PauseJobAsync(jobKey, group, ct);
            }
            else
            {
                await scheduler.ResumeJobAsync(jobKey, group, ct);
            }
        }
        catch (KeyNotFoundException ex)
        {
            return new AiToolActionResult(false, ex.Message);
        }

        return new AiToolActionResult(true, $"已在调度器中{(isPause ? "暂停" : "恢复")}任务：{jobKey}");
    }
}

/// <summary>
/// 提案分组缺省解析：与调度器既有操作口径一致（mudadmin）；空白值同样回落，避免空分组在 Quartz 中寻址失败。
/// </summary>
internal static class SchedulingActionGroups
{
    public static string Resolve(string? group) =>
        string.IsNullOrWhiteSpace(group) ? SchedulingConstants.DefaultGroup : group!;
}

/// <summary>新建自定义任务提案执行器（C3）：复用管理端新增命令，保证校验与落库同一条路径。</summary>
public sealed class SchedulingAddJobActionExecutor(IMediator mediator) : IAiToolActionExecutor
{
    /// <inheritdoc />
    public string ToolKey => AiToolKeys.Business(AiSchedulingToolNames.ProposeAddCustomJob);

    /// <inheritdoc />
    public async Task<AiToolActionResult> ExecuteAsync(string payloadJson, CancellationToken ct = default)
    {
        var payload = SchedulingActionPayload.DeserializeMutation(payloadJson)
                      ?? throw new ServiceException("提案内容已损坏，请重新生成");
        var vo = await mediator.Send(new AddSysJobCommand(payload.Body with { JobId = null }), ct);
        return new AiToolActionResult(true, $"自定义任务已创建：{vo.JobName}（等待执行端收敛）", vo.JobId);
    }
}

/// <summary>修改自定义任务提案执行器（C4）：复用管理端修改命令（执行器不可变）。</summary>
public sealed class SchedulingUpdateJobActionExecutor(IMediator mediator) : IAiToolActionExecutor
{
    /// <inheritdoc />
    public string ToolKey => AiToolKeys.Business(AiSchedulingToolNames.ProposeUpdateCustomJob);

    /// <inheritdoc />
    public async Task<AiToolActionResult> ExecuteAsync(string payloadJson, CancellationToken ct = default)
    {
        var payload = SchedulingActionPayload.DeserializeMutation(payloadJson)
                      ?? throw new ServiceException("提案内容已损坏，请重新生成");
        if (payload.JobId is not { } jobId)
        {
            return new AiToolActionResult(false, "修改提案缺少任务 ID");
        }

        var vo = await mediator.Send(new UpdateSysJobCommand(payload.Body with { JobId = jobId }), ct);
        return new AiToolActionResult(true, $"自定义任务已更新：{vo.JobName}", vo.JobId);
    }
}
