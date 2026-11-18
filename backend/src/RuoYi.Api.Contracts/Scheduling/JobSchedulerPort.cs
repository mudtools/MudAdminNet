using RuoYi.Api.Contracts.Scheduling;
namespace RuoYi.Api.Contracts.Scheduling;

/// <summary>
/// 调度器访问端口（封装 Quartz IScheduler 的常用管理操作；供管理 API 与测试使用）。
/// 本端口为跨层能力抽象：定义于 Contracts（零基础设施依赖，控制器/应用层可引用），
/// 由基础设施层 QuartzJobScheduler 实现（docs §3.1 依赖方向）。
/// </summary>
public interface IJobScheduler
{
    /// <summary>触发某个已注册的执行器（按 name 找到 JobKey 后 TriggerJob）</summary>
    Task TriggerAsync(string executorName, string? jobParams = null, string? wfContext = null, CancellationToken ct = default);

    /// <summary>暂停指定分组（或全部）任务</summary>
    Task PauseAsync(string group = "ruoyi", CancellationToken ct = default);

    /// <summary>恢复指定分组（或全部）任务</summary>
    Task ResumeAsync(string group = "ruoyi", CancellationToken ct = default);

    /// <summary>当前已注册的 JobKey 列表（name,group）</summary>
    Task<IReadOnlyList<(string Name, string Group)>> GetRegisteredJobsAsync(CancellationToken ct = default);
}