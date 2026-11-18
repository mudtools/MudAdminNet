using RuoYi.Api.Contracts.Scheduling;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Quartz;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.Infrastructure.Scheduling;

/// <summary>
/// 调度执行器抽象基类（对齐源端 SnailJob AbstractJobExecutor）：
/// - 统一日志（开始/结束/耗时/结果）
/// - 失败重试委托给 <see cref="IJobRetryPolicy"/>（指数退避，语义对齐源端 max_retry_times/retry_interval）
/// - 结果统一为 <see cref="JobExecutionResult"/>（Success/Failure）
/// - DAG 上下文透传：JobDataMap["wfContext"] 承载 JSON 上下文（对应源 jobArgs.wfContext），
///   支持跨任务上下文读写（账单流任务 alipay→wechat→summary）
/// 子类实现 <see cref="ExecuteCoreAsync"/> 即可；需要分布式语义（广播/分片/MapReduce）时注入对应组件。
/// </summary>
public abstract class RuoYiJob(ILogger logger, IJobRetryPolicy retryPolicy) : IJob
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

    /// <summary>执行入口（IJob）：日志包装 + 重试策略 + 结果记录</summary>
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken ct = default)
    {
        var key = context.JobDetail.Key;
        var executorName = context.MergedJobDataMap.GetString(ExecutorNameKey) ?? key.Name;
        var startedAt = DateTimeOffset.Now;

        Logger.LogInformation("任务开始：{Executor}（job={Job}，fire={Fire}）", executorName, key, context.FireInstanceId);
        try
        {
            var result = await ExecuteWithRetryAsync(context, ct);
            Logger.LogInformation("任务完成：{Executor} 成功={Success}，消息={Message}，耗时={Elapsed}ms",
                executorName, result.IsSuccess, result.Message, (DateTimeOffset.Now - startedAt).TotalMilliseconds);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Logger.LogWarning("任务取消：{Executor}（job={Job}）", executorName, key);
            throw new JobExecutionException($"任务[{executorName}]被取消");
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "任务异常：{Executor}（job={Job}）", executorName, key);
            throw new JobExecutionException($"任务[{executorName}]执行失败: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 重试包装：从 JobDataMap 读取 maxRetryTimes/retryInterval，失败后按指数退避重试。
    /// 语义对齐源端 SnailJob max_retry_times / retry_interval（Polly Retry 语义 → IJobRetryPolicy）。
    /// </summary>
    private async Task<JobExecutionResult> ExecuteWithRetryAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var data = context.MergedJobDataMap;
        var maxRetries = data.GetInt(MaxRetryTimesKey) is var m && m > 0 ? m : 0;
        var intervalSeconds = data.GetInt(RetryIntervalKey) is var i && i > 0 ? i : 5;

        return await RetryPolicy.ExecuteAsync(
            token => ExecuteCoreAsync(context, token),
            maxRetries,
            TimeSpan.FromSeconds(intervalSeconds),
            ct);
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
}