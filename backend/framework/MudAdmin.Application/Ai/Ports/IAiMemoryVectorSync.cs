namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 记忆向量同步端口（AI:Memory:VectorEnabled）：记忆写库成功后异步排队，
/// 由宿主后台任务同步到外部向量集合（进程内立即入队，不阻塞请求）。
/// 队列满或后端不可用时只丢弃并告警，绝不影响记忆主链路。
/// </summary>
public interface IAiMemoryVectorSync
{
    /// <summary>排队一次向量 upsert（embeddingJson 为空表示当前无可用 Embedding，只清理旧点）。</summary>
    void ScheduleUpsert(long memoryId, long userId, long? agentId, string? embeddingJson);

    /// <summary>排队一次向量删除（逻辑删除与批量遗忘共用）。</summary>
    void ScheduleDelete(long memoryId);
}

/// <summary>
/// 未装配 MudAdmin.Ai 的宿主（JobWorker、模块 DI 冒烟）的空实现：
/// 这类宿主不对外提供记忆向量双通道，写操作照常落库即可。
/// </summary>
public sealed class NullAiMemoryVectorSync : IAiMemoryVectorSync
{
    public void ScheduleUpsert(long memoryId, long userId, long? agentId, string? embeddingJson)
    {
    }

    public void ScheduleDelete(long memoryId)
    {
    }
}
