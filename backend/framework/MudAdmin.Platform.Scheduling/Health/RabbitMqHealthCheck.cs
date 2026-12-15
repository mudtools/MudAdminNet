using Microsoft.Extensions.Diagnostics.HealthChecks;

using MudAdmin.Platform.Scheduling;

namespace MudAdmin.Platform.Scheduling.Health;

/// <summary>
/// RabbitMQ 就绪检查（docs/需求说明-01-系统基础设施.md）：读取广播路由既有连接的 IsConnected，
/// 不另建探测连接；仅在 Scheduling:Broadcast:Transport=RabbitMQ 时注册。
/// </summary>
public sealed class RabbitMqHealthCheck(RabbitMqBroadcastRouter router) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(router.IsConnected
            ? HealthCheckResult.Healthy("RabbitMQ 连接正常")
            : HealthCheckResult.Unhealthy("RabbitMQ 未连接（广播路由重连中）"));
}