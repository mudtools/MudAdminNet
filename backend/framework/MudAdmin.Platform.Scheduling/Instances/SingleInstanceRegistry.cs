using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Instances;

/// <summary>
/// 单实例注册表（开发/单机）：固定返回自身；生产替换为 Redis 心跳实现。
/// 角色与管理端/执行端心跳口径一致：管理端 api，执行端取 Scheduling:InstanceRole（默认 worker）。
/// </summary>
public sealed class SingleInstanceRegistry(
    string instanceId,
    string role,
    string? configuredRole = null) : IInstanceRegistry
{
    private readonly string _role = string.Equals(configuredRole, "api", StringComparison.OrdinalIgnoreCase)
        ? "api"
        : string.IsNullOrWhiteSpace(configuredRole) ? role : configuredRole;
    public Task RegisterAsync(string instanceId, string role, CancellationToken ct = default) => Task.CompletedTask;

    public Task UnregisterAsync(string instanceId, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<string>> GetActiveInstancesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>([instanceId]);

    public Task<IReadOnlyList<InstanceHeartbeatInfo>> GetInstancesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<InstanceHeartbeatInfo>>(
            [new InstanceHeartbeatInfo(instanceId, _role, null, Online: true)]);
}
