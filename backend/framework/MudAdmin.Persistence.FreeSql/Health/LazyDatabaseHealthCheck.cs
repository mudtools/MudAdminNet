using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MudAdmin.Persistence.FreeSql.Health;

/// <summary>
/// 数据库就绪检查的解析包装：<see cref="IFreeSql"/> 在"未配置连接串"时解析即抛（中文异常，且 DI 不缓存）。
/// 该异常若发生在 <c>HealthCheckService</c> 的注册工厂里，会穿出中间件被全局异常处理成 HTTP 200 + 错误体，
/// 就绪探针就失去 503 语义（负载均衡会照常放流量）。这里把解析放进检查内部，解析失败即 Unhealthy。
/// </summary>
internal sealed class LazyDatabaseHealthCheck(IServiceProvider services) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        IFreeSql fsql;
        try
        {
            fsql = services.GetRequiredService<IFreeSql>();
        }
        catch (Exception ex)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("数据库连接未配置或不可用", ex));
        }

        return new DatabaseHealthCheck(fsql).CheckHealthAsync(context, cancellationToken);
    }
}
