using Microsoft.Extensions.DependencyInjection;

namespace MudAdmin.AI.Runtime;

/// <summary>
/// 作用域端口解析：单例宿主按次获取 Scoped 端口的唯一入口，
/// 业务类不得直接持有 <see cref="IServiceScopeFactory"/>（由架构门禁白名单收口到本文件）。
/// </summary>
public interface IScopedPortResolver
{
    /// <summary>在独立作用域内解析必需端口并消费；作用域随消费结束释放。</summary>
    Task<TOutput> ResolveAsync<TPort, TOutput>(Func<TPort, CancellationToken, Task<TOutput>> consumer,
        CancellationToken ct = default) where TPort : class;

    /// <summary>在独立作用域内解析必需端口并执行；作用域随消费结束释放。</summary>
    Task ResolveAsync<TPort>(Func<TPort, CancellationToken, Task> consumer,
        CancellationToken ct = default) where TPort : class;

    /// <summary>在独立作用域内解析可选端口并执行；未装配时以 null 调用消费方。</summary>
    Task ResolveOptionalAsync<TPort>(Func<TPort?, CancellationToken, Task> consumer,
        CancellationToken ct = default) where TPort : class;
}

/// <summary>默认实现：每次解析创建独立作用域，消费完成后释放，避免 singleton 捕获 scoped 服务。</summary>
public sealed class ServiceScopePortResolver(IServiceScopeFactory scopeFactory) : IScopedPortResolver
{
    public async Task<TOutput> ResolveAsync<TPort, TOutput>(
        Func<TPort, CancellationToken, Task<TOutput>> consumer, CancellationToken ct = default)
        where TPort : class
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var port = scope.ServiceProvider.GetRequiredService<TPort>();
        return await consumer(port, ct).ConfigureAwait(false);
    }

    public async Task ResolveAsync<TPort>(Func<TPort, CancellationToken, Task> consumer,
        CancellationToken ct = default) where TPort : class
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var port = scope.ServiceProvider.GetRequiredService<TPort>();
        await consumer(port, ct).ConfigureAwait(false);
    }

    public async Task ResolveOptionalAsync<TPort>(Func<TPort?, CancellationToken, Task> consumer,
        CancellationToken ct = default) where TPort : class
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var port = scope.ServiceProvider.GetService<TPort>();
        await consumer(port, ct).ConfigureAwait(false);
    }
}
