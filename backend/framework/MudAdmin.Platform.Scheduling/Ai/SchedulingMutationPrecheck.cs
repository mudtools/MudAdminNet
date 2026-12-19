using System.Globalization;

using Mediator;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Platform.Scheduling.Ai;

/// <summary>
/// C 层变更预检：把「管理面可写 + 运行态寻址 + 领域不变量 + 参数契约 + 名称唯一」的判据收敛到一处，
/// 供 AI 工具与表单共用，避免与命令落库判据漂移。
/// </summary>
public sealed class SchedulingMutationPrecheck(
    IMediator mediator,
    IJobScheduler scheduler,
    IJobExecutorRegistry registry,
    ICronScheduleValidator cronValidator,
    SchedulingChangeDiffer changeDiffer)
{
    /// <summary>内存 JobStore 下管理面不可写（与控制器同文案，避免两处漂移）</summary>
    private const string NotManageableMessage =
        "当前为内存调度模式（Scheduling:UseAdoStore=false）：管理端与执行端不是同一个 JobStore，写操作不会生效";

    /// <summary>C1 手动触发预检（管理面可写、寻址唯一、执行器存在、参数契约）</summary>
    public async Task<TriggerJobPrecheckVo> PrecheckTriggerAsync(string? executorName, string? jobKey,
        string? group, string? jobParams, CancellationToken ct = default)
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

    /// <summary>C2 暂停预检</summary>
    public Task<JobTargetPrecheckVo> PrecheckPauseAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct = default)
        => PrecheckTargetAsync("pause", executorName, jobKey, group, ct);

    /// <summary>C2 恢复预检</summary>
    public Task<JobTargetPrecheckVo> PrecheckResumeAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct = default)
        => PrecheckTargetAsync("resume", executorName, jobKey, group, ct);

    /// <summary>C3 新建自定义任务预检（全套命令规则 + 参数契约 + 名称唯一）</summary>
    public async Task<JobMutationPrecheckVo> PrecheckAddJobAsync(CustomJobBo body, CancellationToken ct = default)
    {
        var definitions = await mediator.Send(new GetCustomJobListQuery(), ct);
        var issues = ValidateMutation(body, null, definitions);
        var plan = issues.Count == 0 ? changeDiffer.ExplainPlan(body) : null;
        return new JobMutationPrecheckVo(issues.Count == 0, [.. issues],
            [.. SchedulingChangeDiffer.PlanChangedFields(body, null)],
            plan is { Valid: true } ? [.. plan.NextFireTimes] : []);
    }

    /// <summary>C4 修改自定义任务预检（执行器不可变 + 全套命令规则）</summary>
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
        var plan = issues.Count == 0 ? changeDiffer.ExplainPlan(body) : null;
        return new JobMutationPrecheckVo(issues.Count == 0, [.. issues],
            [.. SchedulingChangeDiffer.PlanChangedFields(body, current)],
            plan is { Valid: true } ? [.. plan.NextFireTimes] : []);
    }

    /// <summary>校验执行器参数是否满足其语义契约</summary>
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

    private JobExecutorDescriptor? ResolveExecutor(string? executorName)
        => string.IsNullOrWhiteSpace(executorName) ? null : registry.Resolve(executorName);
}
