using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Ai;

/// <summary>
/// 额度解析器：把「用户 × 模型」解析为当日生效的 {次数上限, token 上限}。
/// 优先级：用户级具体 &gt; 用户级通配 &gt; 部门级具体（沿部门链就近）&gt; 部门级通配 &gt; 模型默认。
/// 进程内快照 TTL 60 秒 + 变更广播失效；库异常时沿用最后一次成功快照（与模型注册表同口径）。
/// </summary>
public sealed partial class AiQuotaResolver(
    IServiceScopeFactory scopeFactory,
    IAiModelRegistry modelRegistry,
    IPubSubBus bus,
    ILogger<AiQuotaResolver> logger) : IAiQuotaResolver, IDisposable
{
    /// <summary>额度配置变更广播通道（订阅方只清本地快照，不再二次广播）</summary>
    public const string ChangedChannel = "ai:quota:changed";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile IReadOnlyList<AiQuotaRecord>? _snapshot;
    private DateTimeOffset _loadedAt;

    /// <summary>最后一次成功加载的快照（库抖动时优先服务，而不是让对话直接失败）</summary>
    private volatile IReadOnlyList<AiQuotaRecord>? _lastGood;

    public async Task<AiQuotaLimit> ResolveAsync(long userId, string modelKey, long? deptId,
        CancellationToken ct = default)
    {
        var quotas = await GetSnapshotAsync(ct);
        var model = await modelRegistry.FindAsync(modelKey, ct);

        // ①② 用户级（具体 > 通配）
        var userSpecific = Find(quotas, AiQuotaTargetType.User.ToString(), userId, modelKey);
        if (userSpecific is not null)
        {
            return Limit(userSpecific, AiQuotaSource.UserSpecific);
        }

        var userWildcard = Find(quotas, AiQuotaTargetType.User.ToString(), userId, SysAiQuota.WildcardModelKey);
        if (userWildcard is not null)
        {
            return Limit(userWildcard, AiQuotaSource.UserWildcard);
        }

        // ③④ 部门级（先整条链找具体，再整条链找通配；均从近到远命中即停）
        if (deptId is > 0)
        {
            var chain = await GetDeptChainAsync(deptId.Value, ct);

            var deptSpecific = chain
                .Select(id => Find(quotas, AiQuotaTargetType.Dept.ToString(), id, modelKey))
                .FirstOrDefault(record => record is not null);
            if (deptSpecific is not null)
            {
                return Limit(deptSpecific, AiQuotaSource.DeptSpecific);
            }

            var deptWildcard = chain
                .Select(id => Find(quotas, AiQuotaTargetType.Dept.ToString(), id, SysAiQuota.WildcardModelKey))
                .FirstOrDefault(record => record is not null);
            if (deptWildcard is not null)
            {
                return Limit(deptWildcard, AiQuotaSource.DeptWildcard);
            }
        }

        // ⑤ 模型默认
        return new AiQuotaLimit(model?.DailyCallLimit ?? 0, model?.DailyTokenLimit ?? 0, AiQuotaSource.ModelDefault);
    }

    /// <summary>本机快照失效并广播其它节点（由写命令调用；广播失败仅告警，TTL 兜底）</summary>
    public void Invalidate()
    {
        _snapshot = null;
        _ = BroadcastAsync();
    }

    /// <summary>只清本机快照（订阅方调用，避免广播回声）</summary>
    public void InvalidateLocal() => _snapshot = null;

    /// <summary>容器关闭时释放快照加载信号量。</summary>
    public void Dispose() => _gate.Dispose();

    private static AiQuotaLimit Limit(AiQuotaRecord record, AiQuotaSource source) =>
        new(record.DailyCallLimit, record.DailyTokenLimit, source);

    private static AiQuotaRecord? Find(IReadOnlyList<AiQuotaRecord> quotas, string targetType, long targetId,
        string modelKey)
        => quotas.FirstOrDefault(record =>
            string.Equals(record.TargetType, targetType, StringComparison.Ordinal)
            && record.TargetId == targetId
            && string.Equals(record.ModelKey, modelKey, StringComparison.Ordinal));

    private async Task<IReadOnlyList<long>> GetDeptChainAsync(long deptId, CancellationToken ct)
    {
        try
        {
            // 解析器是单例快照，目录端口是 Scoped：与额度快照同在一个作用域内解析，避免 singleton 捕获 scoped
            await using var scope = scopeFactory.CreateAsyncScope();
            var directory = scope.ServiceProvider.GetRequiredService<ISystemDirectory>();
            return await directory.GetDeptChainAsync(deptId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 部门链读取失败：退化为只看主部门，不影响用户级/模型级额度继续生效
            Log.LogDeptChainFallback(logger, ex, deptId);
            return [deptId];
        }
    }

    private async Task<IReadOnlyList<AiQuotaRecord>> GetSnapshotAsync(CancellationToken ct)
    {
        if (_snapshot is not null && IsFresh())
        {
            return _snapshot;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_snapshot is not null && IsFresh())
            {
                return _snapshot;
            }

            var loaded = await LoadAsync(ct);
            _snapshot = loaded;
            _lastGood = loaded;
            _loadedAt = DateTimeOffset.UtcNow;
            return loaded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var fallback = _snapshot ?? _lastGood;
            if (fallback is not null)
            {
                Log.LogSnapshotFallback(logger, ex, fallback.Count, (int)(DateTimeOffset.UtcNow - _loadedAt).TotalSeconds);
                return fallback;
            }

            Log.LogSnapshotUnavailable(logger, ex);
            throw new ServiceException("AI 额度配置读取失败，请稍后重试");
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool IsFresh() => DateTimeOffset.UtcNow - _loadedAt < CacheTtl;

    private async Task<IReadOnlyList<AiQuotaRecord>> LoadAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAiQuotaStore>();
        return await store.ListAllAsync(ct);
    }

    private async Task BroadcastAsync()
    {
        try
        {
            await bus.PublishAsync(ChangedChannel, Environment.MachineName);
        }
        catch (Exception ex)
        {
            Log.LogBroadcastFailed(logger, ex, (int)CacheTtl.TotalSeconds);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 额度配置读取失败，沿用 {Count} 条缓存快照（{Age} 秒前加载）")]
        public static partial void LogSnapshotFallback(ILogger logger, Exception exception, int count, int age);

        [LoggerMessage(Level = LogLevel.Error, Message = "AI 额度配置读取失败且无可用快照")]
        public static partial void LogSnapshotUnavailable(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "部门链读取失败（部门 {DeptId}），本次仅按主部门匹配部门级额度")]
        public static partial void LogDeptChainFallback(ILogger logger, Exception exception, long deptId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 额度变更广播失败：其它节点将在 {TtlSeconds} 秒内通过快照 TTL 收敛")]
        public static partial void LogBroadcastFailed(ILogger logger, Exception exception, int ttlSeconds);
    }
}
