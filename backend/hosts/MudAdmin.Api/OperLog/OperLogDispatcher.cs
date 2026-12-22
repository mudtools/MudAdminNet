using System.Threading.Channels;

using MudAdmin.Api.Contracts.Events;

namespace MudAdmin.Api.OperLog;

/// <summary>
/// 有界 Channel 实现：容量上限保证高峰期内存有界，满则丢弃最新（丢弃计数在中间件侧），
/// 单消费者（后台派发服务）、多生产者（并发请求）。
/// </summary>
public sealed class OperLogDispatcher : IOperLogDispatcher
{
    /// <summary>队列容量上限；超出后新到日志直接丢弃，防止极端流量下内存无限增长。</summary>
    private const int Capacity = 10_000;

    private readonly Channel<OperLogEvent> _channel = Channel.CreateBounded<OperLogEvent>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });

    public bool TryEnqueue(OperLogEvent entry) => _channel.Writer.TryWrite(entry);

    public ValueTask<OperLogEvent> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}