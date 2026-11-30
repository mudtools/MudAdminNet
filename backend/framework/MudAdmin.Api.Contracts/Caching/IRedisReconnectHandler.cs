namespace MudAdmin.Api.Contracts.Caching;

/// <summary>
/// Redis 连接被替换后需要重建外部状态的组件（典型是发布订阅绑定）。
/// 实现只依赖契约层，避免 AI、SSE 等模块反向引用具体 Redis 适配器。
/// </summary>
public interface IRedisReconnectHandler
{
    /// <summary>新连接已就绪，重建订阅等外部状态；失败时由连接重载器判定为未完成。</summary>
    Task OnRedisReconnectedAsync(CancellationToken ct);
}
