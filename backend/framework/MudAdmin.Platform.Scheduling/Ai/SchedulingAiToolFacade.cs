using System.Globalization;

using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Scheduling.Ai;

/// <summary>
/// 调度中心 AI 工具门面（docs/PRD/调度中心AI工具完善方案.md）：
/// 只读部分编排应用层查询与调度器运行态；写类部分只做「预检」，
/// 实际生效仍由管理端命令 / 执行器在用户确认后完成，避免模型直接改调度拓扑。
/// </summary>
public sealed class SchedulingAiToolFacade(
    IMediator mediator,
    IJobScheduler scheduler,
    IJobExecutorRegistry registry,
    ISchedulePlanExplainer planExplainer,
    ICronScheduleValidator cronValidator,
    IOptions<SchedulingOptions> schedulingOptions,
    IOptions<DeploymentOptions> deploymentOptions,
    TimeProvider timeProvider) : ISchedulingAiToolFacade
{
    /// <summary>执行日志单页最大条数</summary>
    private const int MaxLogPageSize = 20;

    /// <summary>misfire 记录最大条数</summary>
    private const int MaxMisfirePageSize = 50;

    /// <summary>异常全文单次返回上限（A5 分段续读的默认与硬上限）</summary>
    private const int MaxExceptionChars = 8000;

    /// <inheritdoc />
    public async Task<JobOverviewVo> GetOverviewAsync(int hours, CancellationToken ct = default)
        => await mediator.Send(new GetJobOverviewQuery(hours), ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobInfoVo>> GetJobListAsync(string? keyword, string? group, string? source,
        bool? paused, bool includeUnregistered, CancellationToken ct = default)
    {
        var jobs = await BuildSnapshotAsync(ct);
        return jobs
            .Where(job => string.IsNullOrWhiteSpace(group)
                          || string.Equals(job.Group, group, StringComparison.OrdinalIgnoreCase))
            .Where(job => !paused.HasValue || job.Paused == paused.Value)
            .Where(job => string.IsNullOrWhiteSpace(source)
                          || string.Equals(job.Source, source, StringComparison.OrdinalIgnoreCase))
            .Where(job => includeUnregistered || job.Registered)
            .Where(job => MatchesKeyword(job, keyword))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<PageResult<SysJobLogVo>> GetJobLogsAsync(string? jobName, string? executorName, string? status,
        string? logType, DateTime? beginTime, DateTime? endTime, string? keyword, int page, int pageSize,
        CancellationToken ct = default)
    {
        return await mediator.Send(new GetSysJobLogPageQuery(
            new PageQuery
            {
                PageNum = page <= 0 ? PageQuery.DefaultPageNum : page,
                PageSize = Clamp(pageSize, MaxLogPageSize)
            },
            jobName, null, executorName, status, logType, beginTime, endTime, keyword), ct);
    }

    /// <inheritdoc />
    public async Task<JobDiagnosisVo> GetJobDiagnosisAsync(string jobName, string? group, int hours,
        CancellationToken ct = default)
    {
        var diagnosis = await mediator.Send(new GetJobDiagnosisQuery(jobName, group, hours), ct);
        if (diagnosis.HintRules.Contains("error_state_detected", StringComparer.Ordinal))
        {
            return diagnosis;
        }

        IReadOnlyList<JobScheduleItem> jobs;
        try
        {
            jobs = await scheduler.GetJobsAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // 调度器运行态不可用时仍返回日志诊断，不因附加规则缺失让整次诊断失败
            return diagnosis;
        }

        var target = jobs.FirstOrDefault(job =>
            (string.Equals(job.Name, jobName, StringComparison.OrdinalIgnoreCase)
             || string.Equals(job.ExecutorName, jobName, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(group)
                || string.Equals(job.Group, group, StringComparison.OrdinalIgnoreCase)));
        return string.Equals(target?.TriggerState, "ERROR", StringComparison.OrdinalIgnoreCase)
            ? diagnosis with { HintRules = [.. diagnosis.HintRules, "error_state_detected"] }
            : diagnosis;
    }

    /// <inheritdoc />
    public async Task<JobExecutionDetailVo?> GetJobExecutionDetailAsync(long jobLogId, int offset, int maxChars,
        CancellationToken ct = default)
    {
        var log = await mediator.Send(new GetSysJobLogDetailQuery(jobLogId), ct);
        if (log is null)
        {
            return null;
        }

        var exception = log.ExceptionInfo ?? string.Empty;
        var length = Math.Clamp(maxChars <= 0 ? MaxExceptionChars : maxChars, 1, MaxExceptionChars);
        var safeOffset = Math.Max(offset, 0);
        var remaining = Math.Max(exception.Length - safeOffset, 0);
        var chunk = remaining == 0
            ? string.Empty
            : exception.Substring(safeOffset, Math.Min(length, remaining));

        return new JobExecutionDetailVo(
            log.JobLogId,
            log.JobName,
            log.JobDisplayName ?? log.JobName,
            log.JobParams,
            log.Status,
            log.JobMessage,
            chunk,
            log.StartTime,
            log.StopTime,
            log.CostTime,
            log.LogType,
            safeOffset + chunk.Length,
            remaining > length);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JobInstanceVo>> GetJobInstancesAsync(string? role, CancellationToken ct = default)
    {
        var instances = await mediator.Send(new GetJobInstanceQuery(), ct);
        return instances
            .Where(item => string.IsNullOrWhiteSpace(role)
                          || string.Equals(item.Role, role, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.Current)
            .ThenBy(item => item.InstanceId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SysJobLogVo>> GetMisfireRecordsAsync(string? jobName, string? group,
        DateTime? beginTime, DateTime? endTime, int pageSize, CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetSysJobLogPageQuery(
            new PageQuery { PageNum = PageQuery.DefaultPageNum, PageSize = Clamp(pageSize, MaxMisfirePageSize) },
            jobName, group, null, "1", JobLogTypes.Misfire, beginTime, endTime, null), ct);
        return [.. result.Rows];
    }

    /// <inheritdoc />
    public IReadOnlyList<CustomJobExecutorVo> GetExecutorDirectoryAsync(string? keyword,
        CancellationToken ct = default)
        => registry.All.Values
            .Where(descriptor => descriptor.CustomSchedulable
                                    && !string.Equals(descriptor.Group, SchedulingConstants.DemoGroup,
                                        StringComparison.OrdinalIgnoreCase))
            .Where(descriptor => string.IsNullOrWhiteSpace(keyword)
                                    || descriptor.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                                    || (descriptor.Description ?? string.Empty)
                                        .Contains(keyword, StringComparison.OrdinalIgnoreCase))
            .Select(descriptor => new CustomJobExecutorVo(
                descriptor.Name, descriptor.Description, descriptor.ParamsHint, descriptor.ParamsRequired)
            {
                Group = descriptor.Group,
                CustomSchedulable = true,
                ParamsSchema = descriptor.ParamsSchema,
                MaxRetryTimes = descriptor.MaxRetryTimes,
                RetryInterval = descriptor.RetryInterval
            })
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <inheritdoc />
    public async Task<JobInfoVo?> GetCustomJobDefinitionAsync(long? jobId, string? jobKey, string? jobName,
        CancellationToken ct = default)
    {
        var definitions = await mediator.Send(new GetCustomJobListQuery(), ct);
        var matched = definitions.FirstOrDefault(definition =>
            (jobId is > 0 && definition.JobId == jobId.Value.ToString(CultureInfo.InvariantCulture))
            || (!string.IsNullOrWhiteSpace(jobKey)
                && string.Equals(definition.JobKey, jobKey, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(jobName)
                && string.Equals(definition.JobName, jobName, StringComparison.OrdinalIgnoreCase)));
        if (matched is null)
        {
            return null;
        }

        var snapshot = await BuildSnapshotAsync(ct);
        return snapshot.FirstOrDefault(job => job.JobId == matched.JobId);
    }

    /// <inheritdoc />
    public SchedulePlanExplanationDto ExplainTriggerPlanAsync(string triggerType, string? cronExpression,
        int? intervalSeconds, int count, DateTimeOffset? fromTimeUtc, CancellationToken ct = default)
        => planExplainer.Explain(triggerType, cronExpression, intervalSeconds, count, fromTimeUtc);

    /// <inheritdoc />
    public SchedulerConfigSnapshotVo GetSchedulerConfigAsync(CancellationToken ct = default)
    {
        var options = schedulingOptions.Value;
        return new SchedulerConfigSnapshotVo(
            options.UseAdoStore,
            scheduler.Manageable,
            options.InstanceRegistry,
            options.InstanceId,
            options.SchedulerName,
            options.TablePrefix,
            options.InstanceRole,
            deploymentOptions.Value.Profile,
            options.Broadcast.UseRabbitMq ? "RabbitMq" : "InProcess");
    }

    /// <inheritdoc />
    public async Task<TriggerJobPrecheckVo> PrecheckTriggerAsync(string? executorName, string? jobKey, string? group,
        string? jobParams, CancellationToken ct = default)
    {
        var issues = new List<JobActionIssue>();
        if (!scheduler.Manageable)
        {
            issues.Add(new JobActionIssue("not_manageable", NotManageableMessage));
        }

        var runtime = await FindRuntimeAsync(executorName, jobKey, group, ct);
        if (runtime is null)
        {
            issues.Add(new JobActionIssue("task_not_found", "调度器中找不到目标任务（执行端未启动或任务名/标识有误）"));
            return new TriggerJobPrecheckVo(false, [.. issues], null, null);
        }

        issues.AddRange(ValidateParams(runtime.ExecutorName, jobParams));
        return new TriggerJobPrecheckVo(issues.Count == 0, [.. issues], runtime.DisplayName, runtime.NextFireTimeUtc);
    }

    /// <inheritdoc />
    public Task<JobTargetPrecheckVo> PrecheckPauseAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct = default)
        => PrecheckTargetAsync("pause", executorName, jobKey, group, ct);

    /// <inheritdoc />
    public Task<JobTargetPrecheckVo> PrecheckResumeAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct = default)
        => PrecheckTargetAsync("resume", executorName, jobKey, group, ct);

    /// <inheritdoc />
    public async Task<JobMutationPrecheckVo> PrecheckAddJobAsync(CustomJobBo body, CancellationToken ct = default)
    {
        var definitions = await mediator.Send(new GetCustomJobListQuery(), ct);
        var issues = ValidateMutation(body, null, definitions);
        var plan = issues.Count == 0 ? ExplainPlan(body) : null;
        return new JobMutationPrecheckVo(issues.Count == 0, [.. issues], [.. PlanChangedFields(body, null)],
            plan is { Valid: true } ? [.. plan.NextFireTimes] : []);
    }

    /// <inheritdoc />
    public async Task<JobMutationPrecheckVo> PrecheckUpdateJobAsync(long jobId, CustomJobBo body,
        CancellationToken ct = default)
    {
        var definitions = await mediator.Send(new GetCustomJobListQuery(), ct);
        var current = definitions.FirstOrDefault(item =>
            item.JobId == jobId.ToString(CultureInfo.InvariantCulture));
        if (current is null)
        {
            return new JobMutationPrecheckVo(false,
                [new JobActionIssue("job_not_found", $"任务不存在或已被删除：{jobId}")], [], []);
        }

        var issues = new List<JobActionIssue>();
        if (!string.Equals(body.ExecutorName, current.ExecutorName, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new JobActionIssue("executor_immutable", "执行器创建后不可修改"));
        }

        issues.AddRange(ValidateMutation(body, current, definitions));
        var plan = issues.Count == 0 ? ExplainPlan(body) : null;
        return new JobMutationPrecheckVo(issues.Count == 0, [.. issues], [.. PlanChangedFields(body, current)],
            plan is { Valid: true } ? [.. plan.NextFireTimes] : []);
    }

    /// <inheritdoc />
    public IReadOnlyList<JobParameterValidationIssue> ValidateJobParameters(string executorName, string? jobParams)
    {
        var descriptor = ResolveExecutor(executorName);
        if (descriptor is null)
        {
            return [new JobParameterValidationIssue("$", $"执行器不存在或未开放自定义调度：{executorName}")];
        }

        return JobParameterSchemaValidator.Validate(descriptor.ParamsSchema, jobParams);
    }

    private async Task<JobTargetPrecheckVo> PrecheckTargetAsync(string action, string? executorName, string? jobKey,
        string? group, CancellationToken ct)
    {
        var issues = new List<JobActionIssue>();
        if (!scheduler.Manageable)
        {
            issues.Add(new JobActionIssue("not_manageable", NotManageableMessage));
        }

        var runtime = await FindRuntimeAsync(executorName, jobKey, group, ct);
        if (runtime is null)
        {
            issues.Add(new JobActionIssue("task_not_found", "调度器中找不到目标任务（执行端未启动或任务名/标识有误）"));
            return new JobTargetPrecheckVo(false, [.. issues], null, null, false);
        }

        if (action == "resume" && !runtime.Paused)
        {
            issues.Add(new JobActionIssue("already_running", "任务当前未暂停，无需恢复"));
        }

        if (action == "pause" && runtime.Paused)
        {
            issues.Add(new JobActionIssue("already_paused", "任务当前已暂停，无需重复暂停"));
        }

        return new JobTargetPrecheckVo(issues.Count == 0, [.. issues], runtime.DisplayName, runtime.TriggerState,
            runtime.Scheduled);
    }

    /// <summary>按「执行器名」或「JobKey + 分组」定位运行态任务</summary>
    private async Task<JobScheduleItem?> FindRuntimeAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct)
    {
        var jobs = await scheduler.GetJobsAsync(ct);
        if (!string.IsNullOrWhiteSpace(jobKey))
        {
            // 分组缺省与调度器既有操作口径一致（mudadmin）；自定义任务需显式给出 custom 分组
            var effectiveGroup = string.IsNullOrWhiteSpace(group) ? SchedulingConstants.DefaultGroup : group;
            return jobs.FirstOrDefault(job =>
                       string.Equals(job.Name, jobKey, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(job.Group, effectiveGroup, StringComparison.OrdinalIgnoreCase));
        }

        return string.IsNullOrWhiteSpace(executorName)
            ? null
            : jobs.FirstOrDefault(job =>
                string.Equals(job.ExecutorName, executorName, StringComparison.OrdinalIgnoreCase));
    }

    private List<JobActionIssue> ValidateParams(string executorName, string? jobParams)
        => ValidateJobParameters(executorName, jobParams)
            .Select(item => new JobActionIssue("invalid_params", $"{item.Path}：{item.Message}"))
            .ToList();

    /// <summary>变更预检的共用规则：与落库同一判据（领域不变量 + 触发互斥 + 参数契约 + 名称唯一）</summary>
    private List<JobActionIssue> ValidateMutation(CustomJobBo body, CustomJobVo? current,
        IReadOnlyList<CustomJobVo> definitions)
    {
        var issues = new List<JobActionIssue>();
        var triggerType = CustomJobTriggerTypes.Normalize(body.TriggerType);

        var descriptor = ResolveExecutor(body.ExecutorName);
        if (descriptor is null)
        {
            issues.Add(new JobActionIssue("executor_missing",
                $"执行器不存在或未开放自定义调度：{body.ExecutorName}"));
        }

        var normalizedName = (body.JobName ?? string.Empty).Trim();
        if (normalizedName.Length == 0)
        {
            issues.Add(new JobActionIssue("missing_name", "任务名称不能为空"));
        }
        else
        {
            var duplicated = definitions.Any(item =>
                !string.Equals(item.JobId, current?.JobId ?? string.Empty, StringComparison.Ordinal)
                && string.Equals(item.JobName, normalizedName, StringComparison.OrdinalIgnoreCase));
            if (duplicated)
            {
                issues.Add(new JobActionIssue("duplicate_name", $"任务名称已存在：{normalizedName}"));
            }
        }

        try
        {
            // 复用领域聚合的同一套不变量校验（数值区间/长度/字段互斥），避免预检与落库判据漂移
            _ = SysJob.Create(0, normalizedName, body.ExecutorName ?? string.Empty,
                triggerType, body.CronExpression, body.IntervalSeconds,
                body.JobParams, body.MaxRetryTimes, body.RetryInterval, body.Description, body.Paused);
        }
        catch (DomainException ex)
        {
            issues.Add(new JobActionIssue("invalid_definition", ex.Message));
        }

        if (string.Equals(triggerType, CustomJobTriggerTypes.Cron, StringComparison.Ordinal)
            && !cronValidator.IsValid(body.CronExpression))
        {
            issues.Add(new JobActionIssue("invalid_cron", $"Cron 表达式非法：{body.CronExpression}"));
        }

        if (descriptor is not null && descriptor.ParamsRequired && string.IsNullOrWhiteSpace(body.JobParams))
        {
            issues.Add(new JobActionIssue("missing_params", $"执行器 {descriptor.Name} 要求填写执行参数"));
        }

        if (descriptor is not null)
        {
            foreach (var issue in JobParameterSchemaValidator.Validate(descriptor.ParamsSchema, body.JobParams))
            {
                issues.Add(new JobActionIssue("invalid_params", $"{issue.Path}：{issue.Message}"));
            }
        }

        return issues;
    }

    private SchedulePlanExplanationDto ExplainPlan(CustomJobBo body)
        => planExplainer.Explain(CustomJobTriggerTypes.Normalize(body.TriggerType), body.CronExpression,
            body.IntervalSeconds, 3, timeProvider.GetUtcNow().UtcDateTime);

    /// <summary>相对当前定义的变更字段（供卡片标题与摘要使用）</summary>
    private static List<string> PlanChangedFields(CustomJobBo body, CustomJobVo? current)
    {
        if (current is null)
        {
            return ["新增任务"];
        }

        var changed = new List<string>();
        if (!string.Equals((body.JobName ?? string.Empty).Trim(), current.JobName, StringComparison.Ordinal))
        {
            changed.Add("任务名称");
        }

        if (!string.Equals(CustomJobTriggerTypes.Normalize(body.TriggerType ?? current.TriggerType),
                current.TriggerType, StringComparison.Ordinal))
        {
            changed.Add("触发方式");
        }

        if (!string.Equals(body.CronExpression, current.CronExpression, StringComparison.Ordinal))
        {
            changed.Add("Cron 表达式");
        }

        if (body.IntervalSeconds != current.IntervalSeconds)
        {
            changed.Add("固定间隔");
        }

        if (!string.Equals(body.JobParams, current.JobParams, StringComparison.Ordinal))
        {
            changed.Add("执行参数");
        }

        if (body.MaxRetryTimes != current.MaxRetryTimes)
        {
            changed.Add("最大重试次数");
        }

        if (body.RetryInterval != current.RetryInterval)
        {
            changed.Add("重试间隔");
        }

        if (body.Paused != current.Paused)
        {
            changed.Add("启用状态");
        }

        return changed;
    }

    private JobExecutorDescriptor? ResolveExecutor(string? executorName)
        => string.IsNullOrWhiteSpace(executorName) ? null : registry.Resolve(executorName);

    private async Task<IReadOnlyList<JobInfoVo>> BuildSnapshotAsync(CancellationToken ct)
        => JobListSnapshotBuilder.Build(scheduler.Manageable, await scheduler.GetJobsAsync(ct), registry.All,
            await mediator.Send(new GetCustomJobListQuery(), ct));

    private static bool MatchesKeyword(JobInfoVo job, string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return true;
        }

        return (job.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
               || (job.Executor.Contains(keyword, StringComparison.OrdinalIgnoreCase))
               || (job.DisplayName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
               || (job.Description?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static int Clamp(int value, int max) => value <= 0 ? max : Math.Min(value, max);

    /// <summary>内存 JobStore 下管理面不可写（与控制器同文案，避免两处漂移）</summary>
    private const string NotManageableMessage =
        "当前为内存调度模式（Scheduling:UseAdoStore=false）：管理端与执行端不是同一个 JobStore，写操作不会生效";
}
