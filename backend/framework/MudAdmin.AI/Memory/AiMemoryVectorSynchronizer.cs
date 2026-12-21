using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Memory;

/// <summary>
/// 记忆向量同步器（<see cref="IAiMemoryVectorSync"/>）：
/// 记忆写库成功后由命令处理器入队，本任务在后台串行执行 upsert/删除。
/// <para>
/// 约束：① 仅在 <c>Ai:Memory:VectorEnabled</c> 且宿主注册了 <see cref="IAiMemoryVectorStore"/> 时工作；
/// ② 每个任务开独立作用域解析后端（后端为 Scoped/Transient，不能跨请求复用）；
/// ③ 任何异常只告警不抛出——记忆主链路已完成落库，向量落后最多造成召回少一路通道。
/// </para>
/// </summary>
public sealed partial class AiMemoryVectorSynchronizer(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<AiOptions> options,
    ILogger<AiMemoryVectorSynchronizer> logger) : IAiMemoryVectorSync, IDisposable
{
    /// <summary>关停时等待后台任务收敛的最长时间</summary>
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    private readonly System.Threading.Channels.Channel<AiMemoryVectorJob> _queue =
        System.Threading.Channels.Channel.CreateUnbounded<AiMemoryVectorJob>(
            new System.Threading.Channels.UnboundedChannelOptions { SingleReader = true });

    private Task? _worker;
    private int _disposed;

    public void ScheduleUpsert(long memoryId, long userId, long? agentId, string? embeddingJson)
    {
        if (!options.CurrentValue.Memory.VectorEnabled || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        EnsureWorker();
        _queue.Writer.TryWrite(new AiMemoryVectorJob(AiMemoryVectorJobKind.Upsert,
            memoryId, userId, agentId, embeddingJson));
    }

    public void ScheduleDelete(long memoryId)
    {
        if (!options.CurrentValue.Memory.VectorEnabled || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        EnsureWorker();
        _queue.Writer.TryWrite(new AiMemoryVectorJob(AiMemoryVectorJobKind.Delete, memoryId, 0, null, null));
    }

    private void EnsureWorker()
    {
        if (_worker is not null)
        {
            return;
        }

        _worker = Task.Run(ProcessAsync);
    }

    private async Task ProcessAsync()
    {
        await foreach (var job in _queue.Reader.ReadAllAsync())
        {
            try
            {
                await ExecuteAsync(job);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogSyncFailed(logger, ex, job.Kind, job.MemoryId);
            }
        }
    }

    private async Task ExecuteAsync(AiMemoryVectorJob job)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var backend = scope.ServiceProvider.GetService<IAiMemoryVectorStore>();
        if (backend is null)
        {
            // 宿主未装配外部向量后端（模块缺席）：保持纯关系库召回，不打日志轰炸。
            return;
        }

        var collection = AiMemoryVectorKeys.CollectionName(options.CurrentValue.VectorStore.CollectionPrefix);
        if (job.Kind == AiMemoryVectorJobKind.Delete)
        {
            await backend.DeleteAsync([AiMemoryVectorKeys.PointId(job.MemoryId)]);
            return;
        }

        var vector = ParseVector(job.EmbeddingJson);
        if (vector is null)
        {
            // 无可用 Embedding：清理可能残留的旧点，避免召回阶段命中已失效向量。
            await backend.DeleteAsync([AiMemoryVectorKeys.PointId(job.MemoryId)]);
            return;
        }

        // 后端实现均按"存在即跳过"语义幂等声明（Qdrant GET→PUT、PgVector CREATE IF NOT EXISTS），
        // 重复声明成本可忽略；维度与模型绑定，切换维度时会由后端拒绝并记一条告警。
        await backend.EnsureCollectionAsync(vector.Length);
        await backend.UpsertAsync(
        [
            new AiMemoryVectorRecord(AiMemoryVectorKeys.PointId(job.MemoryId), job.MemoryId, job.UserId,
                job.AgentId, vector)
        ]);
    }

    private static float[]? ParseVector(string? embeddingJson)
    {
        if (string.IsNullOrWhiteSpace(embeddingJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<float[]>(embeddingJson, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _queue.Writer.TryComplete();
        try
        {
            _worker?.Wait(ShutdownTimeout);
        }
        catch (AggregateException)
        {
            // 关停期任务内的异常已逐条记日志；此处只需保证进程能退出。
        }
    }

    private enum AiMemoryVectorJobKind
    {
        Upsert,
        Delete
    }

    private sealed record AiMemoryVectorJob(
        AiMemoryVectorJobKind Kind,
        long MemoryId,
        long UserId,
        long? AgentId,
        string? EmbeddingJson);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "记忆向量同步失败（{Kind} memoryId={MemoryId}），本轮仅影响向量召回通道")]
        public static partial void LogSyncFailed(ILogger logger, Exception exception, Enum kind, long memoryId);
    }
}
