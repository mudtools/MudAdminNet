using System.Globalization;

using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.AI.Automation;

/// <summary>新建 AI 自动任务（执行器固定 aiAgentRun，返回任务定义主键字符串）</summary>
public sealed record CreateAiAutoTaskCommand(AiAutoTaskBo Body) : ICommand<string>;

/// <summary>修改 AI 自动任务（归属+执行器守卫；执行器不可变）</summary>
public sealed record UpdateAiAutoTaskCommand(string JobId, AiAutoTaskBo Body) : ICommand<bool>;

/// <summary>删除 AI 自动任务定义（归属+执行器守卫；历史运行记录保留）</summary>
public sealed record DeleteAiAutoTaskCommand(string JobId) : ICommand<bool>;

/// <summary>暂停 AI 自动任务（归属+执行器守卫；只改定义，执行端收敛）</summary>
public sealed record PauseAiAutoTaskCommand(string JobId) : ICommand<bool>;

/// <summary>恢复 AI 自动任务（归属+执行器守卫；只改定义，执行端收敛）</summary>
public sealed record ResumeAiAutoTaskCommand(string JobId) : ICommand<bool>;

/// <summary>立即运行一次 AI 自动任务（归属+执行器守卫 + 调度器可写校验）</summary>
public sealed record TriggerAiAutoTaskCommand(string JobId) : ICommand<bool>;

/// <summary>
/// AI 自动任务命令公共规则：结构化请求转既有自定义任务命令体、归属与执行器守卫。
/// 所有按 jobId 的操作都经 <see cref="LoadOwnedJobAsync(ISysJobRepository,ICurrentUser,string?,CancellationToken)"/>，
/// 非 aiAgentRun 或非本人（且非超管）统一按「不存在或无权操作」处理。
/// </summary>
public static class AiAutoTaskRules
{
    /// <summary>不可见/无权统一文案（防 IDOR 信息泄露）</summary>
    public const string NotFoundMessage = "任务不存在或无权操作";

    /// <summary>总开关关闭时拒绝启用</summary>
    public const string AutomationDisabledMessage = "AI 自动运行总开关未开启，请先保存为草稿（联系管理员开启）";

    /// <summary>内存调度模式下的立即运行拒绝文案</summary>
    public const string NotManageableMessage = "当前为内存调度模式（Scheduling:UseAdoStore=false）：无法立即运行任务";

    /// <summary>任务尚未被执行端物化时的立即运行拒绝文案</summary>
    public const string NotSyncedMessage = "任务尚未同步到执行端，请稍后重试";

    /// <summary>
    /// 把业务化请求组装为既有自定义任务命令体：强制执行器 aiAgentRun、后端生成 job_params、
    /// 不写 Quartz 级重试（沿用执行器默认 0，运行级重试走 retryOnFailure）。
    /// </summary>
    public static CustomJobBo BuildJobBody(AiAutoTaskBo body, long? jobId, bool automationEnabled,
        ICronScheduleValidator cronValidator)
    {
        if (!AiAutoTaskSchedule.TryBuild(body.Schedule, cronValidator, out var triggerType, out var cronExpression,
                out var scheduleError))
        {
            throw new DomainException(scheduleError ?? "执行计划无效");
        }

        if (!body.Paused && !automationEnabled)
        {
            throw new DomainException(AutomationDisabledMessage);
        }

        if (!long.TryParse(body.AgentId?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var agentId)
            || agentId <= 0)
        {
            throw new DomainException("目标智能体不存在或未发布");
        }

        var recipients = new List<long>();
        foreach (var raw in body.RecipientUserIds ?? [])
        {
            if (!long.TryParse(raw?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
                || userId <= 0)
            {
                throw new DomainException("接收人主键必须为正数");
            }

            if (!recipients.Contains(userId))
            {
                recipients.Add(userId);
            }
        }

        var whitelist = (body.WriteToolWhitelist ?? [])
            .Select(static tool => tool?.Trim() ?? string.Empty)
            .Where(static tool => tool.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var identity = string.IsNullOrWhiteSpace(body.RunIdentity)
            ? SysAiAgentRun.IdentityCreator
            : body.RunIdentity.Trim().ToLowerInvariant();

        var task = new AiAgentRunTaskOptions(
            AgentId: agentId,
            TaskPrompt: body.TaskPrompt?.Trim() ?? string.Empty,
            RunIdentity: identity,
            MaxTurns: body.MaxTurns,
            BudgetTokens: body.BudgetTokens,
            TimeoutSeconds: body.TimeoutSeconds,
            WriteToolWhitelist: whitelist.Count > 0 ? whitelist : null,
            RecipientUserIds: recipients.Count > 0 ? recipients : null,
            RetryOnFailure: body.RetryOnFailure);

        var description = string.IsNullOrWhiteSpace(body.Description) ? null : body.Description.Trim();
        return new CustomJobBo(
            JobId: jobId,
            JobName: body.JobName?.Trim(),
            ExecutorName: AiAgentRunTaskOptions.ExecutorName,
            TriggerType: triggerType,
            CronExpression: cronExpression,
            IntervalSeconds: null,
            JobParams: task.ToJobParamsJson(),
            MaxRetryTimes: null,
            RetryInterval: null,
            Description: description,
            Paused: body.Paused);
    }

    /// <summary>按主键加载并校验归属与执行器；不满足统一抛出「不存在或无权操作」</summary>
    public static async Task<SysJob> LoadOwnedJobAsync(ISysJobRepository repository, ICurrentUser currentUser,
        string? jobId, CancellationToken ct)
    {
        if (!long.TryParse(jobId?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            throw new DomainException(NotFoundMessage);
        }

        var job = await repository.GetAsync(id, ct);
        if (job is null
            || !string.Equals(job.ExecutorName, AiAgentRunTaskOptions.ExecutorName, StringComparison.Ordinal)
            || (!currentUser.IsAdmin && job.CreateBy != currentUser.UserId))
        {
            throw new DomainException(NotFoundMessage);
        }

        return job;
    }
}

public sealed class CreateAiAutoTaskCommandHandler(
    IMediator mediator,
    ICronScheduleValidator cronValidator,
    IOptions<AiOptions> options) : ICommandHandler<CreateAiAutoTaskCommand, string>
{
    public async ValueTask<string> Handle(CreateAiAutoTaskCommand command, CancellationToken cancellationToken)
    {
        var body = AiAutoTaskRules.BuildJobBody(command.Body, null, options.Value.Automation.Enabled, cronValidator);
        var created = await mediator.Send(new AddSysJobCommand(body), cancellationToken);
        return created.JobId;
    }
}

public sealed class UpdateAiAutoTaskCommandHandler(
    IMediator mediator,
    ISysJobRepository repository,
    ICurrentUser currentUser,
    ICronScheduleValidator cronValidator,
    IOptions<AiOptions> options) : ICommandHandler<UpdateAiAutoTaskCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateAiAutoTaskCommand command, CancellationToken cancellationToken)
    {
        var job = await AiAutoTaskRules.LoadOwnedJobAsync(repository, currentUser, command.JobId, cancellationToken);
        var body = AiAutoTaskRules.BuildJobBody(command.Body, job.JobId, options.Value.Automation.Enabled,
            cronValidator);
        await mediator.Send(new UpdateSysJobCommand(body), cancellationToken);
        return true;
    }
}

public sealed class DeleteAiAutoTaskCommandHandler(
    IMediator mediator,
    ISysJobRepository repository,
    ICurrentUser currentUser) : ICommandHandler<DeleteAiAutoTaskCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiAutoTaskCommand command, CancellationToken cancellationToken)
    {
        var job = await AiAutoTaskRules.LoadOwnedJobAsync(repository, currentUser, command.JobId, cancellationToken);
        return await mediator.Send(new DeleteSysJobCommand(job.JobId), cancellationToken);
    }
}

public sealed class PauseAiAutoTaskCommandHandler(
    IMediator mediator,
    ISysJobRepository repository,
    ICurrentUser currentUser) : ICommandHandler<PauseAiAutoTaskCommand, bool>
{
    public async ValueTask<bool> Handle(PauseAiAutoTaskCommand command, CancellationToken cancellationToken)
    {
        var job = await AiAutoTaskRules.LoadOwnedJobAsync(repository, currentUser, command.JobId, cancellationToken);
        return await mediator.Send(new PauseSysJobCommand(job.JobId), cancellationToken);
    }
}

public sealed class ResumeAiAutoTaskCommandHandler(
    IMediator mediator,
    ISysJobRepository repository,
    ICurrentUser currentUser,
    IOptions<AiOptions> options) : ICommandHandler<ResumeAiAutoTaskCommand, bool>
{
    public async ValueTask<bool> Handle(ResumeAiAutoTaskCommand command, CancellationToken cancellationToken)
    {
        var job = await AiAutoTaskRules.LoadOwnedJobAsync(repository, currentUser, command.JobId, cancellationToken);
        if (!options.Value.Automation.Enabled)
        {
            throw new DomainException(AiAutoTaskRules.AutomationDisabledMessage);
        }

        return await mediator.Send(new ResumeSysJobCommand(job.JobId), cancellationToken);
    }
}

public sealed class TriggerAiAutoTaskCommandHandler(
    ISysJobRepository repository,
    ICurrentUser currentUser,
    IJobScheduler jobScheduler) : ICommandHandler<TriggerAiAutoTaskCommand, bool>
{
    public async ValueTask<bool> Handle(TriggerAiAutoTaskCommand command, CancellationToken cancellationToken)
    {
        var job = await AiAutoTaskRules.LoadOwnedJobAsync(repository, currentUser, command.JobId, cancellationToken);
        if (!jobScheduler.Manageable)
        {
            throw new DomainException(AiAutoTaskRules.NotManageableMessage);
        }

        try
        {
            await jobScheduler.TriggerByKeyAsync(job.JobKey, job.JobGroup, null, null, cancellationToken);
        }
        catch (KeyNotFoundException)
        {
            throw new DomainException(AiAutoTaskRules.NotSyncedMessage);
        }
        catch (InvalidOperationException ex)
        {
            throw new DomainException(ex.Message);
        }

        return true;
    }
}
