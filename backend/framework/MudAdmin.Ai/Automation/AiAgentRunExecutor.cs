using System.Text.Json;

using Quartz;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai.Automation;

/// <summary>
/// AI 智能体自动运行触发器（docs/PRD/AI智能体自动任务运行时方案.md）：
/// 只做「校验 → 幂等落一行 Pending」，不执行任何 AI 逻辑——长时执行由常驻 Api 的运行时轮询消费。
/// <para>
/// 由实际执行端物化：自定义任务定义经 CustomJobSyncService 按 Cron 注册到执行端调度器，
/// 因此本执行器不得登记进系统任务切片清单（否则会退化为全局周期空跑）。
/// </para>
/// </summary>
[JobExecutor(AiAgentRunExecutor.ExecutorName, Group = "mudadmin", Description = "触发 AI 智能体自动运行",
    CustomSchedulable = true, ParamsRequired = true, ParamsHint = "目标智能体 + 任务提示词 + 运行约束",
    ParamsSchema = AiAgentRunTaskSchema.Json)]
public sealed partial class AiAgentRunExecutor(
    ILogger<AiAgentRunExecutor> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IAiAgentRunStore runStore,
    ISysJobRepository jobRepository,
    ISysUserRepository userRepository,
    TimeProvider timeProvider,
    IOptions<AiOptions> options) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>执行器名（与 sys_job.executor_name 一致，管理端据此开放自定义任务）</summary>
    public const string ExecutorName = "aiAgentRun";

    /// <summary>补跑后缀最大尝试次数（同秒多次补跑时逐个递增，超出按投递失败处理）</summary>
    private const int MaxManualSuffixAttempts = 9;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        var automation = options.Value.Automation;
        if (!automation.Enabled)
        {
            // 总开关关闭时不落任何记录：既有的清理/索引任务不受影响，自动任务整体静默停摆
            return JobExecutionResult.Skipped("AI 自动运行未启用（Ai:Automation:Enabled=false），跳过触发");
        }

        var jobKey = context.JobDetail.Key.Name;
        var jobId = ParseJobId(jobKey);
        var job = jobId is null ? null : await jobRepository.GetByKeyAsync(jobKey, ct);
        if (jobId is null || job is null)
        {
            Log.LogTriggerTargetMissing(Logger, jobKey);
            return JobExecutionResult.Success($"任务定义不存在或键非法，未投递：{jobKey}");
        }

        var ownerUserId = job.CreateBy ?? 0;
        if (ownerUserId <= 0)
        {
            Log.LogTriggerOwnerMissing(Logger, jobId.Value);
            return JobExecutionResult.Success($"任务未记录归属人，未投递：{job.JobName}");
        }

        // 权限已收回的任务不得继续无人值守执行；不投递即避免“账号停用后仍在跑”
        var owner = await userRepository.GetAsync(ownerUserId, ct);
        if (owner is null || owner.IsDisabled)
        {
            Log.LogTriggerOwnerInvalid(Logger, jobId.Value, ownerUserId);
            return JobExecutionResult.Success($"任务创建者已失效，未投递：{ownerUserId}");
        }

        var task = ParseTaskOptions(job.JobParams);
        if (task is null)
        {
            Log.LogTriggerParamsInvalid(Logger, jobId.Value);
            return JobExecutionResult.Success($"任务参数无法解析，未投递：{job.JobName}");
        }

        if (!AiAgentRunTaskValidator.Validate(task, out var taskError))
        {
            Log.LogTriggerParamsInvalid(Logger, jobId.Value);
            return JobExecutionResult.Success($"任务参数非法，未投递：{job.JobName}（{taskError}）");
        }

        var identity = NormalizeIdentity(task.RunIdentity);
        // system 模式无归属语义，写动作不允许存在：直接拒绝落库，而不是静默清空后按只读跑
        // （否则任务看起来「配了写能力」却从未生效，是最难排查的一类配置漂移）
        if (identity == SysAiAgentRun.IdentitySystem && HasWriteTools(task))
        {
            Log.LogTriggerSystemWriteRejected(Logger, jobId.Value);
            return JobExecutionResult.Success(
                $"system 模式不允许声明写工具白名单，未投递：{job.JobName}");
        }

        var executedUserId = identity == SysAiAgentRun.IdentitySystem ? 0 : ownerUserId;
        // FireTimeUtc 恒有值；misfire 补跑场景由 Quartz 给出实际触发时刻，天然互异
        var baseRunKey = SysAiAgentRun.BuildRunKey(jobId.Value, context.FireTimeUtc);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        // 续跑：显式声明 resumeRunId 时复用来源运行的会话（多轮累积）；来源不存在 / 越权 / 跨任务则拒绝投递。
        // 未声明时保持旧口径：会话标识等于本次运行键。
        string? resumeSessionId = null;
        if (task.ResumeRunId is { } resumeRunId)
        {
            var source = await runStore.FindByIdAsync(resumeRunId, ct);
            if (source is null || source.JobId != jobId.Value || source.OwnerUserId != ownerUserId)
            {
                Log.LogTriggerResumeInvalid(Logger, jobId.Value, resumeRunId);
                return JobExecutionResult.Success(
                    $"续跑来源运行不存在、不属于本任务或已不可见，未投递：{resumeRunId}");
            }

            resumeSessionId = source.SessionId;
        }

        // 幂等：同一触发秒重复投递只保留一行；补跑（同一 run_key 已存在）依次追加后缀
        var inserted = false;
        var usedRunKey = baseRunKey;
        for (var attempt = 0; attempt <= MaxManualSuffixAttempts; attempt++)
        {
            usedRunKey = attempt == 0 ? baseRunKey : SysAiAgentRun.BuildManualRunKey(baseRunKey, attempt);
            inserted = await runStore.TryInsertPendingAsync(new AiAgentRunCreate(
                usedRunKey,
                jobId.Value,
                job.JobName,
                ownerUserId,
                identity,
                executedUserId,
                resumeSessionId ?? usedRunKey,
                task.AgentId,
                Math.Max(1, task.MaxTurns ?? automation.MaxTurnsDefault),
                Math.Max(0, task.BudgetTokens ?? 0),
                nowUtc), ct);
            if (inserted)
            {
                break;
            }
        }

        if (!inserted)
        {
            Log.LogTriggerDuplicate(Logger, jobId.Value, baseRunKey);
            return JobExecutionResult.Success($"同一触发窗口的运行记录已存在，未重复投递：{baseRunKey}");
        }

        Log.LogTriggered(Logger, jobId.Value, usedRunKey, identity);
        return JobExecutionResult.Success($"已投递自动运行 {usedRunKey}（身份 {identity}）");
    }

    /// <summary>解析自定义任务键 custom-{JobId}；非法键返回 null（调用方按未投递处理）</summary>
    private static long? ParseJobId(string jobKey)
    {
        if (!jobKey.StartsWith("custom-", StringComparison.Ordinal))
        {
            return null;
        }

        return long.TryParse(jobKey["custom-".Length..], out var jobId) && jobId > 0 ? jobId : null;
    }

    private static AiAgentRunTaskOptions? ParseTaskOptions(string? jobParams)
    {
        if (string.IsNullOrWhiteSpace(jobParams))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AiAgentRunTaskOptions>(jobParams, JsonDefaults.Storage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool HasWriteTools(AiAgentRunTaskOptions task)
        => task.WriteToolWhitelist?.Any(static tool => !string.IsNullOrWhiteSpace(tool)) == true;

    /// <summary>归一化身份模式：未知取值回落 creator（最保守——以真实用户身份执行）</summary>
    private static string NormalizeIdentity(string? runIdentity)
        => string.Equals(runIdentity, SysAiAgentRun.IdentitySystem, StringComparison.OrdinalIgnoreCase)
            ? SysAiAgentRun.IdentitySystem
            : SysAiAgentRun.IdentityCreator;

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行未投递：任务键不存在或非法（{JobKey}）")]
        public static partial void LogTriggerTargetMissing(ILogger logger, string jobKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "自动运行未投递：任务 {JobId} 未记录归属人")]
        public static partial void LogTriggerOwnerMissing(ILogger logger, long jobId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行未投递：任务 {JobId} 的创建者 {OwnerUserId} 已失效（不存在或已停用）")]
        public static partial void LogTriggerOwnerInvalid(ILogger logger, long jobId, long ownerUserId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行未投递：任务 {JobId} 的 job_params 无法解析为运行策略")]
        public static partial void LogTriggerParamsInvalid(ILogger logger, long jobId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行未投递：任务 {JobId} 为 system 身份但声明了写工具白名单（system 仅只读）")]
        public static partial void LogTriggerSystemWriteRejected(ILogger logger, long jobId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "自动运行未投递：续跑来源运行 {ResumeRunId} 非法（不存在 / 越权 / 跨任务）（任务 {JobId}）")]
        public static partial void LogTriggerResumeInvalid(ILogger logger, long jobId, long resumeRunId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "自动运行已投递：任务 {JobId} → {RunKey}（身份 {Identity}）")]
        public static partial void LogTriggered(ILogger logger, long jobId, string runKey, string identity);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "自动运行重复投递已归并：任务 {JobId} → {RunKey}")]
        public static partial void LogTriggerDuplicate(ILogger logger, long jobId, string runKey);
    }
}
