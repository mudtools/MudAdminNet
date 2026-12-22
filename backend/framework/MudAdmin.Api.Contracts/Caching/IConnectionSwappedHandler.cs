namespace MudAdmin.Api.Contracts.Caching;

/// <summary>
/// 基础设施连接被替换后需要重建外部状态的组件（典型是发布订阅绑定、跨节点失效订阅）。
/// 命名保持技术中立：实现只依赖契约层，换用其它 backplane 时本端口无需改名。
/// </summary>
public interface IConnectionSwappedHandler
{
    /// <summary>新连接已就绪，重建订阅等外部状态；失败时由连接重载器判定为未完成。</summary>
    Task OnConnectionSwappedAsync(CancellationToken ct);
}
