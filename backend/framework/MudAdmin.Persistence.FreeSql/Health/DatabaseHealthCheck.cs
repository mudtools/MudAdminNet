using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MudAdmin.Persistence.FreeSql.Health;

/// <summary>
/// 数据库就绪检查（observability-remediation-plan M4）：SELECT 1 探活，3s 超时。
/// 注入 Scoped IFreeSql（健康检查服务按次创建 scope 解析），走与业务相同的连接配置。
/// </summary>
public sealed class DatabaseHealthCheck(IFreeSql fsql) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await fsql.Ado.ExecuteScalarAsync("SELECT 1", cancellationToken: timeout.Token);
            return HealthCheckResult.Healthy("数据库连接正常");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("数据库连接失败", ex);
        }
    }
}