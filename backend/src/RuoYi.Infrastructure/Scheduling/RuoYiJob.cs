using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Logging;

using Quartz;

using RuoYi.Api.Contracts.Scheduling;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Log;

namespace RuoYi.Infrastructure.Scheduling;

/// <summary>
/// 调度执行器抽象基类（对齐源端 SnailJob AbstractJobExecutor）：
/// - 统一日志（开始/结束/耗时/结果）
/// - 失败重试委托给 <see cref="IJobRetryPolicy"/>（指数退避，语义对齐源端 max_retry_times/retry_interval）
/// - 结果统一为 <see cref="JobExecutionResult"/>（Success/Failure）
/// - 执行终态（成功/失败/取消）落 sys_job_log，落库失败仅记错误、绝不影响任务结果
/// - DAG 上下文透传：JobDataMap["wfContext"] 承载 JSON 上下文（对应源 jobArgs.wfContext），
///   支持跨任务上下文读写（账单流任务 alipay→wechat→summary）
/// 子类实现 <see cref="ExecuteCoreAsync"/> 即可；需要分布式语义（广播/分片/MapReduce）时注入对应组件。
/// </summary>
public abstract partial class RuoYiJob(ILogger logger, IJobRetryPolicy retryPolicy, IFreeSql fsql) : IJob
{
    protected ILogger Logger { get; } = logger;

    /// <summary>重试策略（指数退避；默认由注册元数据提供 maxRetryTimes/retryInterval）</summary>
    protected IJobRetryPolicy RetryPolicy { get; } = retryPolicy;

    #region JobDataMap 键（注册表/引导服务与管理 API 共用，语义对齐源端 JobArgs 字段）

    /// <summary>执行器名（注册表写入，供日志/结果记录）</summary>
    public static string ExecutorNameKey => "executorName";

    /// <summary>任务参数（对齐源 jobArgs.jobParams）</summary>
    public static string JobParamsKey => "jobParams";

    /// <summary>DAG 工作流上下文（对齐源 jobArgs.wfContext，JSON 对象字符串）</summary>
    public static string WfContextKey => "wfContext";

    /// <summary>最大重试次数（JobDataMap 覆盖值）</summary>
    public static string MaxRetryTimesKey => "maxRetryTimes";

    /// <summary>重试间隔秒数（JobDataMap 覆盖值）</summary>
    public static string RetryIntervalKey => "retryInterval";

    /// <summary>广播投递标记（由广播订阅服务写入，防止广播执行再次触发广播）</summary>
    public static string BroadcastDeliveredKey => "broadcastDelivered";

    #endregion

    /// <summary>执行入口（IJob）：日志包装 + 重试策略 + 终态落库（成功/失败/取消均记录）</summary>
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken ct = default)
    {
        var key = context.JobDetail.Key;
        var executorName = context.MergedJobDataMap.GetString(ExecutorNameKey) ?? key.Name;
        var startedAt = DateTimeOffset.UtcNow;

        Log.LogInformation1(Logger, executorName, key, context.FireInstanceId);

        var status = "0";
        string? message = null;
        string? exceptionInfo = null;
        try
        {
            var result = await ExecuteWithRetryAsync(context, ct);
            message = result.Message;
            if (!result.IsSuccess)
            {
                // 重试耗尽仍失败：如实记 Error 并抛出，Quartz 触发器记为失败（不再静默视为成功）
                status = "1";
                Log.LogError2(Logger, executorName, key, result.Message, (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds);
                throw new JobExecutionException($"任务[{executorName}]执行失败: {result.Message}");
            }
            Log.LogInformation3(Logger, executorName, result.IsSuccess, result.Message, (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            status = "1";
            message = "任务被取消";
            Log.LogWarning4(Logger, executorName, key);
            throw new JobExecutionException($"任务[{executorName}]被取消");
        }
        catch (JobExecutionException ex)
        {
            status = "1";
            message ??= ex.Message;
            throw; // 失败/取消路径已如实记录，避免二次包装
        }
        catch (Exception ex)
        {
            status = "1";
            message ??= ex.Message;
            exceptionInfo = ex.ToString();
            Log.LogError5(Logger, ex, executorName, key);
            throw new JobExecutionException($"任务[{executorName}]执行失败: {ex.Message}", ex);
        }
        finally
        {
            await WriteJobLogAsync(context, key, executorName, startedAt, status, message, exceptionInfo);
        }
    }

    /// <summary>执行终态落 sys_job_log（字符串按列宽截断）；落库失败仅记 Error，绝不影响任务结果与异常传播</summary>
    private async Task WriteJobLogAsync(IJobExecutionContext context, JobKey key, string executorName,
        DateTimeOffset startedAt, string status, string? message, string? exceptionInfo)
    {
        try
        {
            var stoppedAt = DateTimeOffset.UtcNow;
            await fsql.Insert(new SysJobLog
            {
                JobName = LogFieldTruncator.Truncate(key.Name, 64),
                JobGroup = LogFieldTruncator.Truncate(key.Group, 64),
                ExecutorName = LogFieldTruncator.Truncate(executorName, 128),
                JobParams = LogFieldTruncator.Truncate(context.MergedJobDataMap.GetString(JobParamsKey), 2000),
                Status = status,
                JobMessage = LogFieldTruncator.Truncate(message, 500),
                ExceptionInfo = LogFieldTruncator.Truncate(exceptionInfo, 2000),
                StartTime = startedAt.UtcDateTime,
                StopTime = stoppedAt.UtcDateTime,
                CostTime = (long)(stoppedAt - startedAt).TotalMilliseconds
            }).ExecuteAffrowsAsync();
        }
        catch (Exception ex)
        {
            Log.LogError6(Logger, ex, executorName, key);
        }
    }

    /// <summary>
    /// 重试包装：从 JobDataMap 读取 maxRetryTimes/retryInterval，失败后按指数退避重试。
    /// 语义对齐源端 SnailJob max_retry_times / retry_interval（Polly Retry 语义 → IJobRetryPolicy）。
    /// </summary>
    private async Task<JobExecutionResult> ExecuteWithRetryAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var data = context.MergedJobDataMap;
        // Quartz GetInt 缺键即抛 InvalidCastException：注册表未写重试参数的任务按默认值执行
        var maxRetries = GetIntOrDefault(data, MaxRetryTimesKey, 0);
        var intervalSeconds = GetIntOrDefault(data, RetryIntervalKey, 5);

        return await RetryPolicy.ExecuteAsync(
            token => ExecuteCoreAsync(context, token),
            maxRetries,
            TimeSpan.FromSeconds(intervalSeconds),
            ct);
    }

    private static int GetIntOrDefault(JobDataMap data, string key, int fallback)
    {
        if (!data.TryGetValue(key, out var value) || value is null)
        {
            return fallback;
        }
        var parsed = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        return parsed > 0 ? parsed : fallback;
    }

    /// <summary>子类实现：执行任务并返回结果</summary>
    protected abstract Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct);

    #region DAG 上下文辅助（源 jobArgs.wfContext 语义）

    /// <summary>解析 DAG 工作流上下文（JSON 对象 → 字符串字典；缺失返回空字典）</summary>
    protected static Dictionary<string, string?> ParseWfContext(IJobExecutionContext context)
    {
        var raw = context.MergedJobDataMap.GetString(WfContextKey);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string?>>(raw) ?? [];
        }
        catch (JsonException ex)
        {
            throw new JobExecutionException($"wfContext 不是合法 JSON：{raw}", ex);
        }
    }

    /// <summary>
    /// 把变更后的 DAG 上下文写回持久化的 JobDataMap（scheduler.AddJob(Replacing=true)），
    /// 供后续触发的任务（如账单流中的 summary）读取。
    /// </summary>
    protected async Task UpdatePersistedWfContextAsync(IJobExecutionContext context,
        Dictionary<string, string?> wfContext, CancellationToken ct)
    {
        var scheduler = context.Scheduler;
        var detail = await scheduler.GetJobDetail(context.JobDetail.Key, ct);
        if (detail is null)
        {
            return; // 任务未注册（如被删除），仅执行不写回
        }

        detail.JobDataMap[WfContextKey] = JsonSerializer.Serialize(wfContext);
        await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, ct);
    }

    /// <summary>序列化工作流上下文（供日志/结果消息展示）</summary>
    protected static string SerializeWfContext(Dictionary<string, string?> wfContext)
        => JsonSerializer.Serialize(wfContext);

    #endregion

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "任务开始：{Executor}（job={Job}，fire={Fire}）")]
        public static partial void LogInformation1(ILogger logger, string executor, Quartz.JobKey job, string fire);

        [LoggerMessage(Level = LogLevel.Error, Message = "任务失败：{Executor}（job={Job}），消息={Message}，耗时={Elapsed}ms")]
        public static partial void LogError2(ILogger logger, string executor, Quartz.JobKey job, string message, double elapsed);

        [LoggerMessage(Level = LogLevel.Information, Message = "任务完成：{Executor} 成功={Success}，消息={Message}，耗时={Elapsed}ms")]
        public static partial void LogInformation3(ILogger logger, string executor, bool success, string message, double elapsed);

        [LoggerMessage(Level = LogLevel.Warning, Message = "任务取消：{Executor}（job={Job}）")]
        public static partial void LogWarning4(ILogger logger, string executor, Quartz.JobKey job);

        [LoggerMessage(Level = LogLevel.Error, Message = "任务异常：{Executor}（job={Job}）")]
        public static partial void LogError5(ILogger logger, Exception exception, string executor, Quartz.JobKey job);

        [LoggerMessage(Level = LogLevel.Error, Message = "调度日志落库失败（不影响任务结果）：{Executor}（job={Job}）")]
        public static partial void LogError6(ILogger logger, Exception exception, string executor, Quartz.JobKey job);

    }
}