using Microsoft.Extensions.Diagnostics.HealthChecks;

using StackExchange.Redis;

namespace RuoYi.Infrastructure.Health;

/// <summary>
/// Redis 就绪检查（observability-remediation-plan M4）：PING 探活，3s 超时。
/// IConnectionMultiplexer 为懒连接代理：未配置/不可达时 Ping 抛异常 → Unhealthy，不阻断进程存活。
/// </summary>
public sealed class RedisHealthCheck(IConnectionMultiplexer multiplexer) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await multiplexer.GetDatabase().PingAsync().WaitAsync(timeout.Token);
            return HealthCheckResult.Healthy("Redis 连接正常");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Redis 连接失败", ex);
        }
    }
}