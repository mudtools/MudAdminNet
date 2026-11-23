using RuoYi.Api.Contracts.Scheduling;

namespace RuoYi.Infrastructure.Scheduling.Semantics;

/// <summary>
/// 单实例注册表（开发/单机）：固定返回自身；生产替换为 Redis 心跳实现。
/// </summary>
public sealed class SingleInstanceRegistry(string instanceId, string role) : IInstanceRegistry
{
    public Task RegisterAsync(string instanceId, string role, CancellationToken ct = default) => Task.CompletedTask;

    public Task UnregisterAsync(string instanceId, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<string>> GetActiveInstancesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>([instanceId]);

    public Task<IReadOnlyList<InstanceHeartbeatInfo>> GetInstancesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<InstanceHeartbeatInfo>>(
            [new InstanceHeartbeatInfo(instanceId, role, null, Online: true)]);
}
