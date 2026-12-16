using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai.Tools;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai.Scheduling;

/// <summary>
/// 调度中心 AI 工具（A 只读诊断 / B 定位与计划 / C 受控动作）：
/// 只做参数收敛、JSON 包装、结果预算截断、错误翻译与提案暂存，
/// 事实口径全部由 <see cref="ISchedulingAiToolFacade"/> 承担（实现位于调度适配器）。
/// 端口为可选依赖：核心组合/执行端未装配该端口时服务仍可构建，只是不登记任何工具。
/// </summary>
public sealed class SchedulingAiToolService(
    IEnumerable<ISchedulingAiToolFacade> facades,
    IEnumerable<IAiToolActionStore> actionStores,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IOptions<AiOptions> options)
{
    /// <summary>A1/A4 默认统计窗口（小时）</summary>
    private const int DefaultHours = 24;

    /// <summary>统计窗口上限（小时）</summary>
    private const int MaxHours = 168;

    /// <summary>A3 默认页大小</summary>
    private const int DefaultPageSize = 10;

    /// <summary>A3 单页上限</summary>
    private const int MaxLogPageSize = 20;

    /// <summary>A7 默认/上限条数</summary>
    private const int MisfirePageSize = 20;

    /// <summary>A5 异常全文单次上限</summary>
    private const int MaxExceptionDetailChars = 8000;

    /// <summary>A3 异常摘要上限</summary>
    private const int MaxExceptionSummaryChars = 1500;

    /// <summary>A3 消息摘要上限</summary>
    private const int MaxMessageChars = 200;

    /// <summary>A2 清单返回上限</summary>
    private const int MaxJobListItems = 50;

    /// <summary>A6 实例返回上限</summary>
    private const int MaxInstanceItems = 20;

    /// <summary>B1 执行器目录返回上限</summary>
    private const int MaxExecutorItems = 50;

    /// <summary>B3 默认计划预览条数</summary>
    private const int DefaultPlanCount = 5;

    /// <summary>B3 计划预览上限</summary>
    private const int MaxPlanCount = 10;

    private readonly ISchedulingAiToolFacade? _facade = facades.FirstOrDefault();
    private readonly IAiToolActionStore? _actionStore = actionStores.FirstOrDefault();
    private readonly TimeProvider _timeProvider = timeProvider;

    private static readonly JsonSerializerOptions SerializerOptions =
        JsonDefaults.CreateWeb(options => options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

    private ISchedulingAiToolFacade Facade
        => _facade ?? throw new InvalidOperationException("调度能力未装配，调度 AI 工具不可用");

    private AiDocumentToolOptions ProposalSettings
        => options?.Value.DocumentTools ?? new AiDocumentToolOptions();

    /// <summary>端口已装配才可登记调度工具；缺失时静默不登记（目录/授权页都不出现）</summary>
    public bool Available => _facade is not null;

    /// <summary>是否登记任务类只读工具：需具备调度任务查询权限</summary>
    public bool CanReadJob => HasPermission(MonitorJobPermissionCodes.List);

    /// <summary>是否登记日志类只读工具：需具备调度日志查询权限</summary>
    public bool CanReadJobLog => HasPermission(MonitorJobPermissionCodes.JobLogList);

    /// <summary>是否登记触发提案：提案存储可用且当前用户具备触发权限，避免“能提议但确认必被拒”</summary>
    public bool CanTrigger => _actionStore is not null && HasPermission(MonitorJobPermissionCodes.Trigger);

    /// <summary>是否登记暂停提案</summary>
    public bool CanPause => _actionStore is not null && HasPermission(MonitorJobPermissionCodes.Pause);

    /// <summary>是否登记恢复提案</summary>
    public bool CanResume => _actionStore is not null && HasPermission(MonitorJobPermissionCodes.Resume);

    /// <summary>是否登记新建任务提案</summary>
    public bool CanAddJob => _actionStore is not null && HasPermission(MonitorJobPermissionCodes.Add);

    /// <summary>是否登记修改任务提案</summary>
    public bool CanUpdateJob => _actionStore is not null && HasPermission(MonitorJobPermissionCodes.Edit);

    /// <summary>A1 调度概览</summary>
    public async Task<string> GetSchedulingOverviewJsonAsync(int hours, CancellationToken ct)
    {
        var effectiveHours = hours <= 0 ? DefaultHours : Math.Clamp(hours, 1, MaxHours);
        try
        {
            var overview = await Facade.GetOverviewAsync(effectiveHours, ct);
            return JsonSerializer.Serialize(overview, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_unavailable", Message(ex));
        }
    }

    /// <summary>A2 任务清单（定义 × 运行态归并，超量截断）</summary>
    public async Task<string> QueryJobListJsonAsync(string? keyword, string? group, string? source,
        bool? paused, bool includeUnregistered, CancellationToken ct)
    {
        try
        {
            var jobs = await Facade.GetJobListAsync(keyword, group, source, paused, includeUnregistered, ct);
            var sorted = jobs.OrderBy(job => job.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var truncated = sorted.Count > MaxJobListItems;
            var items = sorted.Take(MaxJobListItems).ToList();
            return JsonSerializer.Serialize(new
            {
                total = sorted.Count,
                truncated,
                items,
                hint = truncated ? "结果已截断，请用更精确的 keyword/group/source 收窄后再查" : null
            }, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_unavailable", Message(ex));
        }
    }

    /// <summary>A3 执行历史分页（异常/消息摘要化，控制 token 成本）</summary>
    public async Task<string> QueryJobLogsJsonAsync(string? jobName, string? executorName, string? status,
        string? logType, DateTime? beginTime, DateTime? endTime, string? keyword, int page, int pageSize,
        CancellationToken ct)
    {
        var effectivePage = Math.Max(1, page);
        var effectiveSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxLogPageSize);
        try
        {
            var result = await Facade.GetJobLogsAsync(jobName, executorName, status, logType, beginTime, endTime,
                keyword, effectivePage, effectiveSize, ct);
            var rows = result.Rows.Select(log => new
            {
                log.JobLogId,
                log.JobName,
                log.JobDisplayName,
                log.Status,
                jobMessage = Summarize(log.JobMessage, MaxMessageChars),
                exceptionSummary = SummarizeException(log.ExceptionInfo),
                log.StartTime,
                log.StopTime,
                log.CostTime,
                log.LogType
            }).ToList();

            return JsonSerializer.Serialize(new { result.Total, rows }, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 日志查询失败多为调度/读模型不可用，不能报成"任务不存在"误导模型重试寻址
            return Error("scheduling_unavailable", Message(ex));
        }
    }

    /// <summary>A4 失败诊断（客观指标 + 规则命中，不含根因断言）</summary>
    public async Task<string> DiagnoseJobFailureJsonAsync(string jobName, string? group, int hours,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(jobName))
        {
            return Error("invalid_arguments", "jobName 不能为空（支持执行器名或自定义任务 JobKey）");
        }

        var effectiveHours = hours <= 0 ? DefaultHours : Math.Clamp(hours, 1, MaxHours);
        try
        {
            var diagnosis = await Facade.GetJobDiagnosisAsync(jobName, group, effectiveHours, ct);
            return JsonSerializer.Serialize(diagnosis, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_unavailable", Message(ex));
        }
    }

    /// <summary>A5 单次执行详情（异常全文分段续读）</summary>
    public async Task<string> GetJobExecutionDetailJsonAsync(long jobLogId, int offset, int maxChars,
        CancellationToken ct)
    {
        if (jobLogId <= 0)
        {
            return Error("invalid_arguments", "jobLogId 必须大于 0");
        }

        var effectiveOffset = Math.Max(offset, 0);
        var effectiveChars = maxChars <= 0 ? MaxExceptionDetailChars : Math.Min(maxChars, MaxExceptionDetailChars);
        try
        {
            var detail = await Facade.GetJobExecutionDetailAsync(jobLogId, effectiveOffset, effectiveChars, ct);
            return detail is null
                ? Error("log_not_found", "执行日志不存在或已被清理")
                : JsonSerializer.Serialize(detail, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_unavailable", Message(ex));
        }
    }

    /// <summary>A6 执行端实例（区分任务问题与宿主问题）</summary>
    public async Task<string> ListJobInstancesJsonAsync(string? role, CancellationToken ct)
    {
        try
        {
            var instances = await Facade.GetJobInstancesAsync(role, ct);
            var truncated = instances.Count > MaxInstanceItems;
            var items = instances.Take(MaxInstanceItems).ToList();
            return JsonSerializer.Serialize(new { total = instances.Count, truncated, items }, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_unavailable", Message(ex));
        }
    }

    /// <summary>A7 misfire 记录</summary>
    public async Task<string> QueryMisfireRecordsJsonAsync(string? jobName, string? group,
        DateTime? beginTime, DateTime? endTime, int pageSize, CancellationToken ct)
    {
        var effectiveSize = pageSize <= 0 ? MisfirePageSize : Math.Min(pageSize, MisfirePageSize);
        try
        {
            var records = await Facade.GetMisfireRecordsAsync(jobName, group, beginTime, endTime, effectiveSize, ct);
            return JsonSerializer.Serialize(new { total = records.Count, records }, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_unavailable", Message(ex));
        }
    }

    /// <summary>B1 可调度执行器目录（含参数契约）；端口为纯内存投影，同步返回</summary>
    public Task<string> ListJobExecutorsJsonAsync(string? keyword, CancellationToken ct)
    {
        try
        {
            var executors = Facade.GetExecutorDirectoryAsync(keyword, ct);
            var truncated = executors.Count > MaxExecutorItems;
            var items = executors.Take(MaxExecutorItems).ToList();
            return Task.FromResult(JsonSerializer.Serialize(
                new { total = executors.Count, truncated, items }, SerializerOptions));
        }
        catch (Exception ex)
        {
            return Task.FromResult(Error("scheduling_unavailable", Message(ex)));
        }
    }

    /// <summary>B2 自定义任务定义与同步状态</summary>
    public async Task<string> GetCustomJobDefinitionJsonAsync(long? jobId, string? jobKey, string? jobName,
        CancellationToken ct)
    {
        if (jobId is null && string.IsNullOrWhiteSpace(jobKey) && string.IsNullOrWhiteSpace(jobName))
        {
            return Error("invalid_arguments", "jobId / jobKey / jobName 至少提供一个");
        }

        try
        {
            var definition = await Facade.GetCustomJobDefinitionAsync(jobId, jobKey, jobName, ct);
            return definition is null
                ? Error("job_not_found", "自定义任务不存在或已被删除")
                : JsonSerializer.Serialize(definition, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_unavailable", Message(ex));
        }
    }

    /// <summary>B3 触发计划解释（未来触发时刻）；端口为纯计算，同步返回</summary>
    public Task<string> ExplainTriggerPlanJsonAsync(string triggerType, string? cronExpression,
        int? intervalSeconds, int count, DateTimeOffset? fromTime, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(triggerType))
        {
            return Task.FromResult(Error("invalid_arguments", "triggerType 不能为空（cron / interval / manual）"));
        }

        var effectiveCount = count <= 0 ? DefaultPlanCount : Math.Min(count, MaxPlanCount);
        try
        {
            var plan = Facade.ExplainTriggerPlanAsync(triggerType, cronExpression, intervalSeconds,
                effectiveCount, fromTime, ct);
            return Task.FromResult(JsonSerializer.Serialize(plan, SerializerOptions));
        }
        catch (Exception ex)
        {
            return Task.FromResult(Error("invalid_plan", Message(ex)));
        }
    }

    /// <summary>B4 调度配置快照；端口为纯内存读取，同步返回</summary>
    public Task<string> CheckSchedulerConfigJsonAsync(CancellationToken ct)
    {
        try
        {
            var config = Facade.GetSchedulerConfigAsync(ct);
            return Task.FromResult(JsonSerializer.Serialize(config, SerializerOptions));
        }
        catch (Exception ex)
        {
            return Task.FromResult(Error("scheduling_unavailable", Message(ex)));
        }
    }

    /// <summary>C1 手动触发提案：预检通过后暂存，用户确认后才真正触发</summary>
    public async Task<string> ProposeTriggerJobJsonAsync(string? executorName, string? jobKey, string? group,
        string? jobParams, string? wfContext, AiTurnToolScope turnScope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(executorName) && string.IsNullOrWhiteSpace(jobKey))
        {
            return Error("invalid_arguments", "executorName 与 jobKey 至少提供一个");
        }

        try
        {
            var precheck = await Facade.PrecheckTriggerAsync(executorName, jobKey, group, jobParams, ct);
            if (!precheck.CanProceed)
            {
                // 预检失败不占用轮级槽位，模型可修正参数后重试
                return Error(PickIssueCode(precheck.Issues), DescribeIssues(precheck.Issues));
            }

            var payload = new SchedulingTriggerActionPayload(executorName, jobKey, group, jobParams, wfContext);
            var target = precheck.TaskDisplayName ?? jobKey ?? executorName ?? string.Empty;
            var summary = $"将手动触发任务「{target}」，确认后立即下发";
            var details = JsonSerializer.Serialize(new
            {
                action = "trigger",
                executorName,
                jobKey,
                group,
                jobParams,
                wfContext,
                preview = new { precheck.TaskDisplayName, precheck.NextFireTime }
            }, SerializerOptions);

            var (proposalId, storeError) = await StoreProposalAsync(turnScope,
                AiToolKeys.Business(AiSchedulingToolNames.ProposeTriggerJob),
                SchedulingActionPayload.SerializeTrigger(payload),
                target, summary, AiPendingActionKinds.SchedulingTrigger, details, ct);
            if (storeError is not null)
            {
                return storeError;
            }

            return JsonSerializer.Serialize(new
            {
                proposalId,
                actionKind = AiPendingActionKinds.SchedulingTrigger,
                taskDisplayName = precheck.TaskDisplayName,
                nextFireTime = precheck.NextFireTime,
                summary,
                details,
                note = "触发不等于执行成功；提案已生成，确认后才会下发，请勿声称已经执行"
            }, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_action_failed", Message(ex));
        }
    }

    /// <summary>C2 暂停提案：预检通过后暂存，用户确认后才下发暂停</summary>
    public Task<string> ProposePauseJobJsonAsync(string? jobKey, string? group, string? executorName,
        AiTurnToolScope turnScope, CancellationToken ct)
        => ProposeTargetAsync(isPause: true, jobKey, group, executorName, turnScope, ct);

    /// <summary>C2 恢复提案：预检通过后暂存，用户确认后才下发恢复</summary>
    public Task<string> ProposeResumeJobJsonAsync(string? jobKey, string? group, string? executorName,
        AiTurnToolScope turnScope, CancellationToken ct)
        => ProposeTargetAsync(isPause: false, jobKey, group, executorName, turnScope, ct);

    /// <summary>C3 新建自定义任务提案：强制暂停态，确认后由管理端命令落库</summary>
    public async Task<string> ProposeAddCustomJobJsonAsync(string bodyJson, AiTurnToolScope turnScope,
        CancellationToken ct)
    {
        if (!TryParseBody(bodyJson, out var body, out var parseError))
        {
            return parseError!;
        }

        // 安全阀：新建一律暂停，模型不可推翻（确认卡片需明示恢复步骤）；触发方式归一化，避免大小写漂移
        var safeBody = body with
        {
            JobId = null,
            Paused = true,
            TriggerType = CustomJobTriggerTypes.Normalize(body.TriggerType)
        };
        try
        {
            var precheck = await Facade.PrecheckAddJobAsync(safeBody, ct);
            if (!precheck.CanProceed)
            {
                return Error(PickIssueCode(precheck.Issues), DescribeIssues(precheck.Issues));
            }

            var payload = new SchedulingJobMutationPayload(null, safeBody);
            var summary = $"将新建自定义任务「{safeBody.JobName}」（暂停态），确认后写入并等待执行端收敛";
            var details = JsonSerializer.Serialize(new
            {
                action = "add_job",
                body = safeBody,
                preview = new { changedFields = precheck.ChangedFields, nextFireTimes = Array.Empty<DateTimeOffset>() }
            }, SerializerOptions);

            var (proposalId, storeError) = await StoreProposalAsync(turnScope,
                AiToolKeys.Business(AiSchedulingToolNames.ProposeAddCustomJob),
                SchedulingActionPayload.SerializeMutation(payload),
                safeBody.JobName ?? "新建任务", summary, AiPendingActionKinds.SchedulingAddJob, details, ct);
            if (storeError is not null)
            {
                return storeError;
            }

            return JsonSerializer.Serialize(new
            {
                proposalId,
                actionKind = AiPendingActionKinds.SchedulingAddJob,
                jobName = safeBody.JobName,
                executorName = safeBody.ExecutorName,
                summary,
                details,
                note = "新建后为暂停态，需在调度中心恢复后才会按计划执行；提案已生成，确认后才会写入"
            }, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_action_failed", Message(ex));
        }
    }

    /// <summary>C4 修改自定义任务提案：执行器不可变，确认后走既有修改命令</summary>
    public async Task<string> ProposeUpdateCustomJobJsonAsync(long jobId, string bodyJson, AiTurnToolScope turnScope,
        CancellationToken ct)
    {
        if (jobId <= 0)
        {
            return Error("invalid_arguments", "jobId 必须大于 0");
        }

        if (!TryParseBody(bodyJson, out var body, out var parseError))
        {
            return parseError!;
        }

        var safeBody = body with
        {
            JobId = jobId,
            TriggerType = CustomJobTriggerTypes.Normalize(body.TriggerType)
        };
        try
        {
            var precheck = await Facade.PrecheckUpdateJobAsync(jobId, safeBody, ct);
            if (!precheck.CanProceed)
            {
                return Error(PickIssueCode(precheck.Issues), DescribeIssues(precheck.Issues));
            }

            var payload = new SchedulingJobMutationPayload(jobId, safeBody);
            var summary = $"将修改自定义任务「{safeBody.JobName}」，确认后立即生效";
            var jobIdText = jobId.ToString(CultureInfo.InvariantCulture);
            var details = JsonSerializer.Serialize(new
            {
                action = "update_job",
                jobId = jobIdText,
                body = safeBody with { JobId = null },
                preview = new { precheck.ChangedFields, precheck.NextFireTimes }
            }, SerializerOptions);

            var (proposalId, storeError) = await StoreProposalAsync(turnScope,
                AiToolKeys.Business(AiSchedulingToolNames.ProposeUpdateCustomJob),
                SchedulingActionPayload.SerializeMutation(payload),
                safeBody.JobName ?? $"任务 {jobId}", summary, AiPendingActionKinds.SchedulingUpdateJob, details, ct);
            if (storeError is not null)
            {
                return storeError;
            }

            return JsonSerializer.Serialize(new
            {
                proposalId,
                actionKind = AiPendingActionKinds.SchedulingUpdateJob,
                jobId = jobIdText,
                jobName = safeBody.JobName,
                summary,
                details,
                note = "提案已生成，确认后才会写入；执行器不可修改"
            }, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_action_failed", Message(ex));
        }
    }

    /// <summary>C2 暂停/恢复共用：同一预检口径，仅动作方向不同</summary>
    private async Task<string> ProposeTargetAsync(bool isPause, string? jobKey, string? group,
        string? executorName, AiTurnToolScope turnScope, CancellationToken ct)
    {
        var action = isPause ? "pause" : "resume";
        var actionLabel = isPause ? "暂停" : "恢复";
        if (string.IsNullOrWhiteSpace(jobKey) && string.IsNullOrWhiteSpace(executorName))
        {
            return Error("invalid_arguments", "jobKey 与 executorName 至少提供一个");
        }

        try
        {
            var precheck = isPause
                ? await Facade.PrecheckPauseAsync(executorName, jobKey, group, ct)
                : await Facade.PrecheckResumeAsync(executorName, jobKey, group, ct);
            if (!precheck.CanProceed)
            {
                return Error(PickIssueCode(precheck.Issues), DescribeIssues(precheck.Issues));
            }

            var payload = new SchedulingTargetActionPayload(executorName, jobKey, group, action);
            var target = precheck.TaskDisplayName ?? jobKey ?? executorName ?? string.Empty;
            var summary = $"将{actionLabel}任务「{target}」，确认后立即下发";
            var details = JsonSerializer.Serialize(new
            {
                action,
                executorName,
                jobKey,
                group,
                preview = new { precheck.TaskDisplayName, precheck.TriggerState, precheck.Scheduled }
            }, SerializerOptions);

            var toolKey = isPause
                ? AiSchedulingToolNames.ProposePauseJob
                : AiSchedulingToolNames.ProposeResumeJob;
            var kind = isPause ? AiPendingActionKinds.SchedulingPause : AiPendingActionKinds.SchedulingResume;
            var (proposalId, storeError) = await StoreProposalAsync(turnScope,
                AiToolKeys.Business(toolKey),
                SchedulingActionPayload.SerializeTarget(payload),
                target, summary, kind, details, ct);
            if (storeError is not null)
            {
                return storeError;
            }

            return JsonSerializer.Serialize(new
            {
                proposalId,
                actionKind = kind,
                taskDisplayName = precheck.TaskDisplayName,
                triggerState = precheck.TriggerState,
                summary,
                details,
                note = "提案已生成，确认后才会下发；调度中心页面状态可能在一个同步周期后变化"
            }, SerializerOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error("scheduling_action_failed", Message(ex));
        }
    }

    /// <summary>
    /// 暂存提案并占用本轮槽位。返回 proposalId；失败时返回可读错误 JSON（含槽位归还）。
    /// </summary>
    private async Task<(long ProposalId, string? Error)> StoreProposalAsync(AiTurnToolScope turnScope,
        string toolKey, string payloadJson, string title, string summary, string actionKind,
        string detailsJson, CancellationToken ct)
    {
        if (!turnScope.Proposals.TryClaim(out var limitReason))
        {
            return (0, Error("proposal_limit_reached", limitReason));
        }

        if (_actionStore is null)
        {
            turnScope.Proposals.RollbackClaim();
            return (0, Error("scheduling_action_failed", "提案存储不可用，无法生成提案"));
        }

        try
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var proposalId = await _actionStore.CreateAsync(new AiToolActionCreate(
                turnScope.SessionId, turnScope.UserId, toolKey, payloadJson,
                now.AddMinutes(Math.Max(1, ProposalSettings.ProposalTtlMinutes))), ct);

            turnScope.Proposals.SetPending(new AiPendingAction(
                proposalId, title, string.Empty, summary, actionKind, detailsJson, toolKey));

            return (proposalId, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 落库失败时归还轮级槽位，允许模型修正参数后重试
            turnScope.Proposals.RollbackClaim();
            return (0, Error("scheduling_action_failed", Message(ex)));
        }
    }

    /// <summary>解析任务定义请求体：只接受 JSON object，字段缺失交给预检给出稳定错误码。</summary>
    private bool TryParseBody(string? json, out CustomJobBo body, out string? error)
    {
        body = null!;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = Error("invalid_arguments", "body 不能为空（JSON 对象，含 jobName/executorName/triggerType 等）");
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<CustomJobBo>(json, SerializerOptions);
            if (parsed is null)
            {
                error = Error("invalid_arguments", "body 必须是 JSON 对象");
                return false;
            }

            body = parsed;
            return true;
        }
        catch (JsonException ex)
        {
            error = Error("invalid_arguments", $"body 不是合法 JSON：{ex.Message}");
            return false;
        }
    }

    /// <summary>多个预检问题按首个稳定错误码收敛（顺序即门面给出的优先级）。</summary>
    private static string PickIssueCode(IReadOnlyList<JobActionIssue> issues)
        => issues.Count > 0 ? issues[0].Code : "invalid_arguments";

    private static string DescribeIssues(IReadOnlyList<JobActionIssue> issues)
        => string.Join("；", issues.Select(item => item.Message));

    /// <summary>消息摘要：控制单条文本 token 成本</summary>
    private static string? Summarize(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        return text.Length <= max ? text : text[..max] + "…";
    }

    /// <summary>异常摘要：只保留首行（异常类型 + 消息），避免整段堆栈进入上下文</summary>
    private static string? SummarizeException(string? exceptionInfo)
    {
        if (string.IsNullOrWhiteSpace(exceptionInfo))
        {
            return null;
        }

        var firstLine = exceptionInfo.Split('\n', StringSplitOptions.TrimEntries)[0];
        return Summarize(firstLine, MaxExceptionSummaryChars);
    }

    /// <summary>功能权限门：提案登记与确认端点同口径（超管旁路）</summary>
    private bool HasPermission(string permission)
    {
        var user = currentUser?.LoginUser;
        return user is not null
               && (user.IsSuperAdmin || PermissionChecker.HasAnyPermission(user.MenuPermission, [permission]));
    }

    private static string Message(Exception ex)
        => string.IsNullOrWhiteSpace(ex.Message) ? "调度服务暂不可用" : ex.Message;

    private static string Error(string code, string message)
        => JsonSerializer.Serialize(new { error = code, message }, SerializerOptions);
}
