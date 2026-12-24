namespace MudAdmin.Modules.AiKnowledge.Events;

/// <summary>
/// 校对发布请求通道：通知处理器只入队即返回（不阻塞命令请求），
/// 由执行端 <c>AiKnowledgeOcrProofreadDispatcher</c> 单读者串行消费，避免并发争抢模型资源。
/// <para>
/// 通道有界：管理端形态（不注册派发服务）或派发暂停时会持续收到请求，
/// 写满后丢弃最旧请求，最终一致性由兜底任务按滞留时长扫描保证。
/// </para>
/// </summary>
public sealed class AiKnowledgeOcrProofreadRequestChannel(int capacity = 1000)
{
    private readonly System.Threading.Channels.Channel<long> _channel =
        System.Threading.Channels.Channel.CreateBounded<long>(new System.Threading.Channels.BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest
        });

    /// <summary>入队一个待执行校对任务；队列满时丢弃最旧请求，写入不阻塞。</summary>
    public ValueTask EnqueueAsync(long taskId, CancellationToken ct = default)
    {
        _channel.Writer.TryWrite(taskId);
        return ValueTask.CompletedTask;
    }

    /// <summary>消费侧：随宿主停止自然结束。</summary>
    public System.Collections.Generic.IAsyncEnumerable<long> ReadAllAsync(CancellationToken ct)
        => _channel.Reader.ReadAllAsync(ct);
}
