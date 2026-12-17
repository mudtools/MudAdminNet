using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Caching;

namespace MudAdmin.Install;

/// <summary>
/// 唯一持有 <see cref="IServiceScopeFactory"/> 的类型化会话适配器（服务定位门禁白名单文件）：
/// 只为安装自检解析运行期容器里的数据库与缓存连接，不向步骤暴露 <see cref="IServiceProvider"/>。
/// </summary>
public sealed class InstallRuntimeScope(IServiceScopeFactory scopeFactory)
{
    /// <summary>打开一个运行期作用域会话（调用方负责 Dispose）。</summary>
    public InstallRuntimeSession OpenSession() => new(scopeFactory.CreateScope());
}

/// <summary>运行期会话：懒解析、随用随释放；不暴露底层提供者。</summary>
public sealed class InstallRuntimeSession : IDisposable
{
    private readonly IServiceScope _scope;

    public InstallRuntimeSession(IServiceScope scope)
    {
        _scope = scope;
    }

    /// <summary>运行期数据库连接（每次从作用域解析，异常由调用方收敛）。</summary>
    public IFreeSql Database => _scope.ServiceProvider.GetRequiredService<IFreeSql>();

    /// <summary>缓存读写往返自检（走运行期 ICacheStore，即与业务完全相同的连接与序列化路径）。</summary>
    public async Task<bool> ProbeCacheRoundTripAsync(CancellationToken cancellationToken)
    {
        try
        {
            var cache = _scope.ServiceProvider.GetRequiredService<ICacheStore>();
            var key = $"install:verify:{Guid.NewGuid():N}";
            await cache.SetAsync(key, "ok", TimeSpan.FromMinutes(1), cancellationToken);
            var value = await cache.GetAsync<string>(key, cancellationToken);
            await cache.RemoveAsync(key, cancellationToken);
            return value == "ok";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>释放运行期作用域。</summary>
    public void Dispose() => _scope.Dispose();
}
