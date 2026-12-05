using MudAdmin.Api.Contracts.Scheduling;
namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 广播语义端口（对应源端 SnailJob 广播任务，docs/需求说明-01-系统基础设施.md）：
/// Quartz 集群中 cron 触发器默认只在单实例执行，广播任务需要通过 fanout 触发全部实例。
/// 生产实现基于 RabbitMQ fanout exchange；开发/无 MQ 环境可注册进程内实现。
/// </summary>
public interface IBroadcastRouter
{
    /// <summary>向全部实例广播一个任务执行请求（fanout 语义）</summary>
    Task PublishAsync(BroadcastMessage message, CancellationToken ct = default);

    /// <summary>注册本实例的广播处理者（JobWorker 启动时注册执行器）</summary>
    IDisposable Subscribe(Func<BroadcastMessage, CancellationToken, Task> handler);
}

/// <summary>广播消息载体（对齐源端 JobArgs；jobParams + 执行器名）</summary>
public sealed record BroadcastMessage(string ExecutorName, string? JobParams, string? WfContext);