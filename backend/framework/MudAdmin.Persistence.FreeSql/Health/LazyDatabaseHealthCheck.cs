using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MudAdmin.Persistence.FreeSql.Health;

/// <summary>
/// 数据库就绪检查的解析包装：<see cref="IFreeSql"/> 在"未配置连接串"时解析即抛（中文异常，且 DI 不缓存）。
/// 该异常若发生在注册工厂里，会穿出中间件被全局异常处理成 HTTP 200 + 错误体，
/// 就绪探针就失去 503 语义（负载均衡会照常放流量）。这里把解析放进检查内部，解析失败即 Unhealthy。
/// 作用域经 <see cref="IServiceScopeFactory"/> 显式创建，不依赖健康检查框架的提供程序作用域行为。
/// </summary>
internal sealed class LazyDatabaseHealthCheck(IServiceScopeFactory scopeFactory) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        IFreeSql fsql;
        try
        {
            using var scope = scopeFactory.CreateScope();
            fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        }
        catch (Exception ex)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("数据库连接未配置或不可用", ex));
        }

        return new DatabaseHealthCheck(fsql).CheckHealthAsync(context, cancellationToken);
    }
}
