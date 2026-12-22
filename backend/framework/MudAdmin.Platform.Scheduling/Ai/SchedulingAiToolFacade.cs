using System.Globalization;

using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Scheduling.Ai;

/// <summary>
/// 调度中心 AI 工具门面（docs/需求说明-05-AI.md）：
/// 只读部分编排应用层查询与调度器运行态；写类部分只做「预检」，
/// 实际生效仍由管理端命令 / 执行器在用户确认后完成，避免模型直接改调度拓扑。
/// </summary>
public sealed class SchedulingAiToolFacade(
    IMediator mediator,
    IJobScheduler scheduler,
    IJobExecutorRegistry registry,
    ISchedulePlanExplainer planExplainer,
    SchedulingMutationPrecheck mutationPrecheck,
    IOptions<MudAdmin.SharedKernel.Options.SchedulingOptions> schedulingOptions,
    IOptions<DeploymentOptions> deploymentOptions) : ISchedulingAiToolFacade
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
        var filter = new JobListFilter(keyword, group, source, paused, includeUnregistered);
        return jobs.Where(filter.Matches).ToList();
    }

    /// <inheritdoc />
    public async Task<PageResult<SysJobLogVo>> GetJobLogsAsync(string? jobName, string? executorName, string? status,
        string? logType, DateTime? beginTime, DateTime? endTime, string? keyword, int page, int pageSize,
        CancellationToken ct = default)
    {
        var spec = new JobLogQuerySpec(jobName, null, executorName, status, logType,
            beginTime, endTime, keyword, page, pageSize);
        return await mediator.Send(spec.ToQuery(MaxLogPageSize), ct);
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
        var spec = new JobLogQuerySpec(jobName, group, null, "1", JobLogTypes.Misfire,
            beginTime, endTime, null, PageQuery.DefaultPageNum, pageSize);
        var result = await mediator.Send(spec.ToQuery(MaxMisfirePageSize), ct);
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
    public Task<TriggerJobPrecheckVo> PrecheckTriggerAsync(string? executorName, string? jobKey, string? group,
        string? jobParams, CancellationToken ct = default)
        => mutationPrecheck.PrecheckTriggerAsync(executorName, jobKey, group, jobParams, ct);

    /// <inheritdoc />
    public Task<JobTargetPrecheckVo> PrecheckPauseAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct = default)
        => mutationPrecheck.PrecheckPauseAsync(executorName, jobKey, group, ct);

    /// <inheritdoc />
    public Task<JobTargetPrecheckVo> PrecheckResumeAsync(string? executorName, string? jobKey, string? group,
        CancellationToken ct = default)
        => mutationPrecheck.PrecheckResumeAsync(executorName, jobKey, group, ct);

    /// <inheritdoc />
    public Task<JobMutationPrecheckVo> PrecheckAddJobAsync(CustomJobBo body, CancellationToken ct = default)
        => mutationPrecheck.PrecheckAddJobAsync(body, ct);

    /// <inheritdoc />
    public Task<JobMutationPrecheckVo> PrecheckUpdateJobAsync(long jobId, CustomJobBo body,
        CancellationToken ct = default)
        => mutationPrecheck.PrecheckUpdateJobAsync(jobId, body, ct);

    /// <inheritdoc />
    public IReadOnlyList<JobParameterValidationIssue> ValidateJobParameters(string executorName, string? jobParams)
        => mutationPrecheck.ValidateJobParameters(executorName, jobParams);

    private async Task<IReadOnlyList<JobInfoVo>> BuildSnapshotAsync(CancellationToken ct)
        => JobListSnapshotBuilder.Build(scheduler.Manageable, await scheduler.GetJobsAsync(ct), registry.All,
            await mediator.Send(new GetCustomJobListQuery(), ct));

    /// <summary>
    /// 任务列表筛选条件对象：把五个散参数收敛为一个纯判据，避免调用点逐参拼装时错位。
    /// </summary>
    private sealed record JobListFilter(string? Keyword, string? Group, string? Source, bool? Paused, bool IncludeUnregistered)
    {
        public bool Matches(JobInfoVo job) =>
            (string.IsNullOrWhiteSpace(Group) || string.Equals(job.Group, Group, StringComparison.OrdinalIgnoreCase))
            && (!Paused.HasValue || job.Paused == Paused.Value)
            && (string.IsNullOrWhiteSpace(Source) || string.Equals(job.Source, Source, StringComparison.OrdinalIgnoreCase))
            && (IncludeUnregistered || job.Registered)
            && MatchesKeyword(job, Keyword);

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
    }

    /// <summary>
    /// 执行日志分页查询参数对象（契约接口签名冻结，仅聚合实现内部的拼装）：
    /// 分页兜底与页大小收敛在 ToQuery 一处，两个入口（列表 / misfire）共用同一形状。
    /// </summary>
    private sealed record JobLogQuerySpec(string? JobName, string? Group, string? ExecutorName, string? Status,
        string? LogType, DateTime? BeginTime, DateTime? EndTime, string? Keyword, int Page, int PageSize)
    {
        internal GetSysJobLogPageQuery ToQuery(int pageSizeMax)
            => new(
                new PageQuery
                {
                    PageNum = Page <= 0 ? PageQuery.DefaultPageNum : Page,
                    PageSize = Clamp(PageSize, pageSizeMax)
                },
                JobName, Group, ExecutorName, Status, LogType, BeginTime, EndTime, Keyword);
    }

    private static int Clamp(int value, int max) => value <= 0 ? max : Math.Min(value, max);
}
