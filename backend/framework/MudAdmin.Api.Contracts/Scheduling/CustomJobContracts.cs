// 触发方式与校验常量已下沉 SharedKernel.Constants（Domain 实体需要，Domain 不引用 Api.Contracts）
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 自定义任务来源与同步状态常量（JobInfoVo.Source / SyncState）。
/// </summary>
public static class CustomJobSources
{
    /// <summary>代码定义的系统任务</summary>
    public const string System = "system";

    /// <summary>运行期新增的自定义任务</summary>
    public const string Custom = "custom";
}

/// <summary>
/// 自定义任务同步状态：定义存在但执行端尚未物化/计划不一致为 pending；
/// 执行器不存在或未开放为 executorMissing；否则 synced（DEV-13/D-17）。
/// </summary>
public static class CustomJobSyncStates
{
    /// <summary>定义已物化且运行态计划一致</summary>
    public const string Synced = "synced";

    /// <summary>定义存在但未物化或计划不一致（等待执行端收敛）</summary>
    public const string Pending = "pending";

    /// <summary>执行器不存在或未开放自定义调度</summary>
    public const string ExecutorMissing = "executorMissing";
}

/// <summary>
/// 自定义任务定义快照（执行端同步器的只读输入；由 Persistence 侧从 sys_job 读取）。
/// 同步器读取失败必须保留现有拓扑并跳过本轮，绝不能把异常当作空集合。
/// </summary>
public sealed record CustomJobDefinitionSnapshot(
    long JobId,
    string JobKey,
    string JobName,
    string ExecutorName,
    string TriggerType,
    string? CronExpression,
    int? IntervalSeconds,
    string? JobParams,
    int? MaxRetryTimes,
    int? RetryInterval,
    bool Paused);

/// <summary>
/// 自定义任务定义源（业务库 sys_job 的只读快照；Api 与执行端共用同一份定义）。
/// </summary>
public interface ICustomJobDefinitionSource
{
    /// <summary>读取全部启用/暂停的定义快照（读取异常向上抛出，由调用方决定降级语义）</summary>
    Task<IReadOnlyList<CustomJobDefinitionSnapshot>> LoadAllAsync(CancellationToken ct = default);
}

/// <summary>
/// Cron 语法校验端口（Quartz 表达式；实现位于调度适配器，应用层不引用 Quartz）。
/// </summary>
public interface ICronScheduleValidator
{
    /// <summary>表达式是否为合法 Quartz Cron（长度与格式任一不满足即 false）</summary>
    bool IsValid(string? expression);
}
