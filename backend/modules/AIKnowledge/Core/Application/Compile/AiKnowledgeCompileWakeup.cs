namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// 编译派发进程内唤醒 hint：只表示"数据库里可能有活干"，不承载任务本体。
/// 容量 1 + DropWrite：信号丢失由派发器兜底轮询补偿，因此绝不能用于传递请求内容。
/// </summary>
public sealed class AiKnowledgeCompileWakeup
{
    private readonly System.Threading.Channels.Channel<bool> _channel =
        System.Threading.Channels.Channel.CreateBounded<bool>(
            new System.Threading.Channels.BoundedChannelOptions(1)
            {
                FullMode = System.Threading.Channels.BoundedChannelFullMode.DropWrite,
                // 派发器可能有多个轮询读者（多实例/多 worker），读取侧不做单读者假设。
                SingleReader = false,
                SingleWriter = false
            });

    /// <summary>写入唤醒信号；队列已满时丢弃本次信号，不阻塞入队调用方。</summary>
    public void Signal()
    {
        _channel.Writer.TryWrite(true);
    }

    /// <summary>等待一次有效信号；取消或通道结束返回 false。</summary>
    public async ValueTask<bool> WaitAsync(CancellationToken ct)
    {
        while (_channel.Reader.TryRead(out _))
        {
            return true;
        }
        if (ct.IsCancellationRequested)
        {
            return false;
        }
        try
        {
            return await _channel.Reader.WaitToReadAsync(ct).AsTask().ConfigureAwait(false)
                   && _channel.Reader.TryRead(out _);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
