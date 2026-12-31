using System.Globalization;

using FreeSql;

using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.AI.Automation;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// AI 自动任务定义列表读模型：任务来源为 sys_job（执行器 aiAgentRun），
/// 合并调度运行态（复用 JobListSnapshotBuilder）、智能体名称/可用性与最近一次运行摘要。
/// 非超管只返回本人创建的任务（与运行记录读模型同口径）。
/// </summary>
public sealed class GetAiAutoTaskListQueryHandler(
    ISysJobRepository jobRepository,
    IJobScheduler jobScheduler,
    IJobExecutorRegistry executorRegistry,
    IAiAgentRuntimeReader agentReader,
    IFreeSql fsql,
    ICurrentUser currentUser) : IQueryHandler<GetAiAutoTaskListQuery, IReadOnlyList<AiAutoTaskDto>>
{
    public async ValueTask<IReadOnlyList<AiAutoTaskDto>> Handle(GetAiAutoTaskListQuery query,
        CancellationToken cancellationToken)
    {
        var jobs = await jobRepository.ListByExecutorNameAsync(AiAgentRunTaskOptions.ExecutorName, cancellationToken);
        var visible = jobs
            .Where(job => currentUser.IsAdmin || job.CreateBy == currentUser.UserId)
            .OrderByDescending(job => job.CreateTime)
            .ThenByDescending(job => job.JobId)
            .ToList();
        if (visible.Count == 0)
        {
            return [];
        }

        var definitions = visible.Select(SysJobVoMapper.ToVo).ToList();
        var runtime = await jobScheduler.GetJobsAsync(cancellationToken);
        var merged = JobListSnapshotBuilder.Build(jobScheduler.Manageable, runtime, executorRegistry.All, definitions);
        var snapshotByJobId = merged
            .Where(static item => item.JobId is not null)
            .GroupBy(static item => item.JobId!, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);

        var parsed = visible
            .Select(job => (Job: job, Task: AiAgentRunTaskOptions.Parse(job.JobParams)))
            .ToList();

        var agentIds = parsed
            .Where(static item => item.Task is { AgentId: > 0 })
            .Select(static item => item.Task!.AgentId)
            .Distinct()
            .ToList();
        var agentNames = new Dictionary<long, string>();
        var availableAgents = new HashSet<long>();
        if (agentIds.Count > 0)
        {
            var agents = await fsql.Select<SysAiAgent>()
                .Where(agent => agentIds.Contains(agent.Id))
                .ToListAsync(agent => new { agent.Id, agent.Name }, cancellationToken);
            agentNames = agents
                .GroupBy(static agent => agent.Id)
                .ToDictionary(static group => group.Key, static group => group.First().Name);
            var published = await agentReader.ListPublishedByIdsAsync(agentIds, AiAgentDomains.Admin, cancellationToken);
            availableAgents = published.Select(static agent => agent.AgentId).ToHashSet();
        }

        var jobIds = visible.Select(static job => job.JobId).ToList();
        var latestRows = await fsql.Select<SysAiAgentRun>()
            .Where(run => jobIds.Contains(run.JobId))
            .GroupBy(run => run.JobId)
            .ToListAsync(group => new { JobId = group.Key, LatestId = group.Max(group.Value.Id) }, cancellationToken);
        var latestIds = latestRows.Select(static row => row.LatestId).ToList();
        var latestRuns = new Dictionary<long, SysAiAgentRun>();
        if (latestIds.Count > 0)
        {
            var runs = await fsql.Select<SysAiAgentRun>()
                .Where(run => latestIds.Contains(run.Id))
                .ToListAsync(cancellationToken);
            latestRuns = runs
                .GroupBy(static run => run.JobId)
                .ToDictionary(static group => group.Key,
                    static group => group.OrderByDescending(run => run.CreateTime).ThenByDescending(run => run.Id).First());
        }

        var result = new List<AiAutoTaskDto>(visible.Count);
        foreach (var (job, task) in parsed)
        {
            var jobIdText = job.JobId.ToString(CultureInfo.InvariantCulture);
            snapshotByJobId.TryGetValue(jobIdText, out var snapshot);
            var agentId = task is { AgentId: > 0 }
                ? task.AgentId.ToString(CultureInfo.InvariantCulture)
                : null;
            var agentName = task is { AgentId: > 0 } && agentNames.TryGetValue(task.AgentId, out var name)
                ? name
                : null;
            var agentAvailable = task is { AgentId: > 0 } && availableAgents.Contains(task.AgentId);
            latestRuns.TryGetValue(job.JobId, out var latestRun);

            result.Add(new AiAutoTaskDto(
                JobId: jobIdText,
                JobName: job.JobName,
                Description: job.Description,
                AgentId: agentId,
                AgentName: agentName,
                AgentAvailable: agentAvailable,
                TaskPrompt: task?.TaskPrompt ?? string.Empty,
                RunIdentity: string.Equals(task?.RunIdentity, SysAiAgentRun.IdentitySystem,
                    StringComparison.OrdinalIgnoreCase)
                    ? SysAiAgentRun.IdentitySystem
                    : SysAiAgentRun.IdentityCreator,
                MaxTurns: task?.MaxTurns,
                BudgetTokens: task?.BudgetTokens,
                TimeoutSeconds: task?.TimeoutSeconds,
                WriteToolWhitelist: task?.WriteToolWhitelist?.Where(static tool => !string.IsNullOrWhiteSpace(tool))
                    .ToList() ?? [],
                RecipientUserIds: task?.RecipientUserIds?.Select(static id => id.ToString(CultureInfo.InvariantCulture))
                    .ToList() ?? [],
                RetryOnFailure: task?.RetryOnFailure ?? false,
                TriggerType: job.TriggerType,
                CronExpression: job.CronExpression,
                IntervalSeconds: job.IntervalSeconds,
                Schedule: AiAutoTaskSchedule.Parse(job.TriggerType, job.CronExpression),
                Paused: snapshot?.Paused ?? job.Paused,
                Scheduled: snapshot?.Scheduled
                           ?? !string.Equals(job.TriggerType, CustomJobTriggerTypes.Manual, StringComparison.Ordinal),
                SyncState: snapshot?.SyncState,
                TriggerState: snapshot?.TriggerState,
                NextFireTime: snapshot?.NextFireTime,
                Manageable: snapshot?.Manageable ?? jobScheduler.Manageable,
                OwnerUserId: (job.CreateBy ?? 0).ToString(CultureInfo.InvariantCulture),
                LastRun: latestRun is null
                    ? null
                    : new AiAutoTaskLastRunDto(
                        Id: latestRun.Id.ToString(CultureInfo.InvariantCulture),
                        Status: latestRun.Status,
                        ResultSummary: latestRun.ResultSummary,
                        ErrorCode: latestRun.ErrorCode,
                        FinishedAt: latestRun.FinishedAt,
                        CreateTime: latestRun.CreateTime,
                        DeliveryStatus: latestRun.DeliveryStatus),
                CreateTime: job.CreateTime,
                UpdateTime: job.UpdateTime));
        }

        return result;
    }
}

/// <summary>AI 自动任务表单与筛选元数据：开关、默认值/上限、当前用户、已发布智能体、可写工具候选</summary>
public sealed class GetAiAutoTaskOptionsQueryHandler(
    IAiAgentRuntimeReader agentReader,
    ICurrentUser currentUser,
    IOptions<AiOptions> options,
    IAiToolCatalog? toolCatalog = null) : IQueryHandler<GetAiAutoTaskOptionsQuery, AiAutoTaskOptionsDto>
{
    public async ValueTask<AiAutoTaskOptionsDto> Handle(GetAiAutoTaskOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var automation = options.Value.Automation;
        var agents = await agentReader.ListPublishedAsync(AiAgentDomains.Admin, cancellationToken);
        var agentOptions = agents
            .OrderBy(static agent => agent.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static agent => new AiAutoTaskAgentOption(
                agent.AgentId.ToString(CultureInfo.InvariantCulture), agent.Name, agent.Description, agent.Icon))
            .ToList();

        var tools = await AiAgentRunToolPolicy.AllowedWriteToolsAsync(toolCatalog, cancellationToken);
        var toolOptions = tools
            .Select(static tool => new AiAutoTaskToolOption(tool.ToolKey, tool.Name, tool.DisplayName,
                tool.Description))
            .ToList();

        AiAutoTaskCurrentUserDto? loginUser = null;
        if (currentUser.LoginUser is { UserId: { } userId } login)
        {
            loginUser = new AiAutoTaskCurrentUserDto(
                userId.ToString(CultureInfo.InvariantCulture),
                string.IsNullOrWhiteSpace(login.Nickname) ? login.Username ?? userId.ToString(CultureInfo.InvariantCulture) : login.Nickname);
        }

        var limits = new AiAutoTaskLimitsDto(
            TaskPromptMaxChars: AiAgentRunTaskOptions.MaxTaskPromptChars,
            JobNameMaxChars: CustomJobConstants.MaxJobNameLength,
            DescriptionMaxChars: CustomJobConstants.MaxDescriptionLength,
            MaxWriteToolWhitelist: AiAgentRunTaskOptions.MaxWriteToolWhitelist,
            MaxRecipientUserIds: AiAgentRunTaskOptions.MaxRecipientUserIds,
            MaxTurnsMin: 1,
            MaxTurnsMax: 50,
            TimeoutSecondsMin: 10,
            TimeoutSecondsMax: 3600,
            MaxTurnsDefault: automation.MaxTurnsDefault,
            TimeoutSecondsDefault: automation.TimeoutSecondsDefault);

        return new AiAutoTaskOptionsDto(automation.Enabled, limits, loginUser, agentOptions, toolOptions);
    }
}

/// <summary>接收人检索：仅启用用户，最小字段，按关键字模糊匹配并硬限 20 条</summary>
public sealed class SearchAiAutoTaskRecipientsQueryHandler(IFreeSql fsql)
    : IQueryHandler<SearchAiAutoTaskRecipientsQuery, IReadOnlyList<AiAutoTaskRecipientOption>>
{
    /// <summary>单次返回上限</summary>
    private const int MaxRecipients = 20;

    public async ValueTask<IReadOnlyList<AiAutoTaskRecipientOption>> Handle(SearchAiAutoTaskRecipientsQuery query,
        CancellationToken cancellationToken)
    {
        var keyword = query.Keyword?.Trim();
        var select = fsql.Select<SysUser>().Where(user => user.Status == SystemConstants.Normal);
        if (!string.IsNullOrEmpty(keyword))
        {
            select = select.Where(user => user.NickName.Contains(keyword) || user.UserName.Contains(keyword));
        }

        var rows = await select
            .OrderBy(user => user.UserName)
            .Take(MaxRecipients)
            .ToListAsync(user => new { user.UserId, user.NickName, user.UserName }, cancellationToken);
        return rows
            .Select(static row => new AiAutoTaskRecipientOption(
                row.UserId.ToString(CultureInfo.InvariantCulture),
                string.IsNullOrWhiteSpace(row.NickName) ? row.UserName : row.NickName,
                row.UserName))
            .ToList();
    }
}

/// <summary>执行计划换算与未来触发预览：与保存共用换算规则，未来时刻由调度解释器给出</summary>
public sealed class PreviewAiAutoTaskScheduleQueryHandler(
    ICronScheduleValidator cronValidator,
    ISchedulePlanExplainer planExplainer)
    : IQueryHandler<PreviewAiAutoTaskScheduleQuery, AiAutoTaskSchedulePreviewDto>
{
    /// <summary>预览返回的未来触发次数</summary>
    private const int PreviewCount = 3;

    public ValueTask<AiAutoTaskSchedulePreviewDto> Handle(PreviewAiAutoTaskScheduleQuery query,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (!AiAutoTaskSchedule.TryBuild(query.Schedule, cronValidator, out var triggerType, out var cronExpression,
                out var error))
        {
            return ValueTask.FromResult(new AiAutoTaskSchedulePreviewDto(
                triggerType, cronExpression, false, error, []));
        }

        var plan = planExplainer.Explain(triggerType, cronExpression, null, PreviewCount, null);
        return ValueTask.FromResult(plan.Valid
            ? new AiAutoTaskSchedulePreviewDto(triggerType, cronExpression, true, null, plan.NextFireTimes)
            : new AiAutoTaskSchedulePreviewDto(triggerType, cronExpression, false, plan.HumanReadableNote, []));
    }
}
