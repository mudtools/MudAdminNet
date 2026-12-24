namespace MudAdmin.Modules.AiKnowledge.Events;

/// <summary>
/// 编译请求：索引完成钩子与管理端重编共用。<see cref="Force"/> 为 true 时忽略 digest 复用。
/// </summary>
public readonly record struct AiKnowledgeCompileRequest(long KnowledgeId, long DocumentId, bool Force = false);

/// <summary>
/// 编译请求通道：入队即返回（不阻塞索引命令与接口响应），
/// 由执行端 <c>AiKnowledgeCompileDispatcher</c> 单读者串行消费，避免并发重编争抢写者位。
/// <para>
/// 与索引通道同构：有界 + 丢弃最旧；同一文档重复入队天然幂等（digest 命中直接复用）。
/// </para>
/// </summary>
public sealed class AiKnowledgeCompileRequestChannel(int capacity = 1000)
{
    private readonly System.Threading.Channels.Channel<AiKnowledgeCompileRequest> _channel =
        System.Threading.Channels.Channel.CreateBounded<AiKnowledgeCompileRequest>(
            new System.Threading.Channels.BoundedChannelOptions(capacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest
            });

    /// <summary>入队一个待编译请求；队列满时丢弃最旧请求，写入不阻塞。</summary>
    public ValueTask EnqueueAsync(AiKnowledgeCompileRequest request, CancellationToken ct = default)
    {
        _channel.Writer.TryWrite(request);
        return ValueTask.CompletedTask;
    }

    /// <summary>消费侧：随宿主停止自然结束。</summary>
    public System.Collections.Generic.IAsyncEnumerable<AiKnowledgeCompileRequest> ReadAllAsync(CancellationToken ct)
        => _channel.Reader.ReadAllAsync(ct);
}
