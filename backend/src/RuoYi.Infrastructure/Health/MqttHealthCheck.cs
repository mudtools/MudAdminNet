using Microsoft.Extensions.Diagnostics.HealthChecks;

using RuoYi.Infrastructure.Integration.Mqtt;

namespace RuoYi.Infrastructure.Health;

/// <summary>
/// MQTT 就绪检查（observability-remediation-plan M4）：读取客户端宿主既有连接的 IsConnected，
/// 不另建探测连接；仅在 Mqtt:Enabled=true 时注册。
/// </summary>
public sealed class MqttHealthCheck(MqttConnection connection) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(connection.IsConnected
            ? HealthCheckResult.Healthy("MQTT 连接正常")
            : HealthCheckResult.Unhealthy("MQTT 未连接（重连中）"));
}