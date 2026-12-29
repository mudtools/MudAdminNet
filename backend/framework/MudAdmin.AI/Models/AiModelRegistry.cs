using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.AI.Runtime;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;

namespace MudAdmin.AI.Models;

/// <summary>
/// AI 模型运行时注册表（docs/需求说明-05-AI.md）：
/// 进程内快照 TTL 60 秒；写命令经 <see cref="Invalidate"/> 本机失效并广播其它节点；
/// 库异常时回落到最后一次成功快照（不静默回落到"文件配置"——该兜底已删除）。
/// <para>
/// 注册为 Singleton（快照需跨请求复用），仓储是 Scoped，因此每次加载经
/// <see cref="IScopedPortResolver"/> 建独立作用域（与 <c>McpSessionStore</c>/发件箱中继同口径）。
/// </para>
/// </summary>
public sealed partial class AiModelRegistry(
    IScopedPortResolver scopedPorts,
    IAiChatClientProvider clientProvider,
    IPubSubBus bus,
    ILogger<AiModelRegistry> logger) : IAiModelRegistry, IDisposable
{
    /// <summary>模型清单变更广播通道（订阅方只清本地快照，不再二次广播）</summary>
    public const string ChangedChannel = "ai:model:changed";

    /// <summary>快照 TTL：多实例下最坏 60 秒漂移，广播可达时立即失效</summary>
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile ModelSnapshot? _snapshot;

    /// <summary>最后一次成功加载的快照（跨 Invalidate 保留：库抖动时优先服务，而不是让对话直接失败）</summary>
    private volatile ModelSnapshot? _lastGood;

    /// <summary>当前快照（启用集合 + 默认 key）</summary>
    private sealed record ModelSnapshot(
        IReadOnlyList<AiModelDescriptor> Enabled,
        string? DefaultKey,
        DateTimeOffset LoadedAt);

    public async Task<AiModelDescriptor> ResolveAsync(string? modelKey, CancellationToken ct = default)
    {
        var snapshot = await GetSnapshotAsync(ct);
        if (snapshot.Enabled.Count == 0)
        {
            // 模型解析失败统一归 model_unavailable（PRD 2.1.2）：与智能体问题分流，前端指向模型配置
            throw new AiChatException(AiChatErrorCodes.ModelUnavailable,
                "AI 能力未启用：请在「AI 模型配置」中启用一个模型");
        }

        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return snapshot.Enabled.FirstOrDefault(model => model.ModelKey == snapshot.DefaultKey)
                   ?? snapshot.Enabled[0];
        }

        var key = modelKey.Trim();
        return snapshot.Enabled.FirstOrDefault(model => string.Equals(model.ModelKey, key, StringComparison.Ordinal))
               ?? throw new AiChatException(AiChatErrorCodes.ModelUnavailable,
                   "所选模型不可用，请刷新页面后重选");
    }

    public async Task<AiModelDescriptor?> FindAsync(string? modelKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return null;
        }

        var key = modelKey.Trim();
        return (await GetSnapshotAsync(ct)).Enabled
            .FirstOrDefault(model => string.Equals(model.ModelKey, key, StringComparison.Ordinal));
    }

    public async Task<IReadOnlyList<AiModelDescriptor>> ListEnabledAsync(CancellationToken ct = default)
        => (await GetSnapshotAsync(ct)).Enabled;

    public void Invalidate()
    {
        InvalidateLocal();
        // 广播只是"加速收敛"，失败不影响正确性（TTL 兜底）
        _ = BroadcastAsync();
    }

    /// <summary>只清本机快照（订阅方调用，避免广播回声）</summary>
    public void InvalidateLocal() => _snapshot = null;

    /// <summary>容器关闭时释放快照加载信号量。</summary>
    public void Dispose() => _gate.Dispose();

    private async Task<ModelSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        var current = _snapshot;
        if (current is not null && IsFresh(current))
        {
            return current;
        }

        await _gate.WaitAsync(ct);
        try
        {
            current = _snapshot;
            if (current is not null && IsFresh(current))
            {
                return current;
            }

            var snapshot = new ModelSnapshot(await LoadAsync(ct), null, DateTimeOffset.UtcNow);
            snapshot = snapshot with
            {
                DefaultKey = snapshot.Enabled.FirstOrDefault(model => model.IsDefault)?.ModelKey
            };

            // 失效后 current 为 null，仍需与上一次成功快照对比，才能释放被停用/删除模型的客户端
            ReleaseMissing(current ?? _lastGood, snapshot);
            _snapshot = snapshot;
            _lastGood = snapshot;
            return snapshot;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 库不可用：沿用最后一次成功快照（多实例/数据库抖动时不打断正在进行的对话）
            var fallback = current ?? _lastGood;
            if (fallback is not null)
            {
                Log.LogSnapshotFallback(logger, ex, fallback.Enabled.Count, (int)(DateTimeOffset.UtcNow - fallback.LoadedAt).TotalSeconds);
                return fallback;
            }

            Log.LogSnapshotUnavailable(logger, ex);
            throw new ServiceException("AI 模型清单读取失败，请稍后重试");
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool IsFresh(ModelSnapshot snapshot) => DateTimeOffset.UtcNow - snapshot.LoadedAt < CacheTtl;

    private Task<IReadOnlyList<AiModelDescriptor>> LoadAsync(CancellationToken ct)
        => scopedPorts.ResolveAsync<ISysAiModelRepository, IReadOnlyList<AiModelDescriptor>>(
            async (repository, innerCt) =>
            {
                var entities = await repository.ListEnabledAsync(innerCt).ConfigureAwait(false);
                return entities
                    .Where(entity => string.Equals(entity.ModelType, AiModelTypes.Chat,
                        StringComparison.OrdinalIgnoreCase))
                    .Select(ToDescriptor)
                    .ToList();
            }, ct);

    /// <summary>停用/删除的模型：释放其 IChatClient，避免长期运行后残留连接</summary>
    private void ReleaseMissing(ModelSnapshot? previous, ModelSnapshot next)
    {
        if (previous is null || previous.Enabled.Count == 0)
        {
            return;
        }

        var alive = next.Enabled.Select(model => model.ModelKey).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in previous.Enabled.Where(model => !alive.Contains(model.ModelKey)))
        {
            clientProvider.Release(gone.ModelKey);
            Log.LogClientReleased(logger, gone.ModelKey);
        }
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

    /// <summary>实体 → 运行时描述（唯一映射点）</summary>
    public static AiModelDescriptor ToDescriptor(SysAiModel entity) => new(
        entity.Id,
        entity.ModelKey,
        entity.DisplayName,
        entity.Provider,
        entity.BaseUrl,
        entity.ModelName,
        entity.ApiKey,
        entity.TimeoutSeconds,
        entity.MaxContextMessages,
        entity.SystemPrompt,
        entity.SupportsToolCalls,
        entity.IsDefaultModel,
        entity.GetFallbackChain(),
        entity.DailyCallLimit,
        entity.DailyTokenLimit,
        entity.SupportsImageInput,
        entity.ModelType,
        entity.Temperature,
        entity.TopP,
        entity.MaxOutputTokens,
        entity.Dimension,
        entity.ReasoningEffort,
        entity.ReasoningOutput,
        entity.ContextWindowTokens);


    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "读取 AI 模型清单失败，沿用 {Count} 条缓存快照（{Age} 秒前加载）")]
        public static partial void LogSnapshotFallback(ILogger logger, Exception exception, int count, int age);

        [LoggerMessage(Level = LogLevel.Error, Message = "读取 AI 模型清单失败且无可用快照")]
        public static partial void LogSnapshotUnavailable(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "AI 模型 {ModelKey} 已停用或删除，释放其模型客户端")]
        public static partial void LogClientReleased(ILogger logger, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型变更广播失败：其它节点将在 {TtlSeconds} 秒内通过快照 TTL 收敛")]
        public static partial void LogBroadcastFailed(ILogger logger, Exception exception, int ttlSeconds);
    }
}
