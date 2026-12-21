using MudAdmin.Modules.AiKnowledge.Events;

namespace MudAdmin.Modules.AiKnowledge.Tests.Events;

public sealed class AiKnowledgeIndexRequestChannelTests
{
    [Fact]
    public async Task 入队后应由单读者按写入顺序读出()
    {
        var channel = new AiKnowledgeIndexRequestChannel();
        await channel.EnqueueAsync(100);
        await channel.EnqueueAsync(101);

        var reader = channel.ReadAllAsync(CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(100, reader.Current);
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(101, reader.Current);
    }

    [Fact]
    public async Task 多写入者并发入队不应丢失请求()
    {
        var channel = new AiKnowledgeIndexRequestChannel();
        await Task.WhenAll(Enumerable.Range(1, 20).Select(index => channel.EnqueueAsync(index).AsTask()));

        var received = new List<long>();
        await foreach (var documentId in channel.ReadAllAsync(CancellationToken.None))
        {
            received.Add(documentId);
            if (received.Count == 20)
            {
                break;
            }
        }

        Assert.Equal(Enumerable.Range(1, 20).Select(index => (long)index).OrderBy(id => id),
            received.OrderBy(id => id));
    }

    [Fact]
    public async Task 队列满时应丢弃最旧请求且不阻塞写入()
    {
        var channel = new AiKnowledgeIndexRequestChannel(capacity: 2);
        await channel.EnqueueAsync(1);
        await channel.EnqueueAsync(2);
        await channel.EnqueueAsync(3);

        // 无派发消费者时（如管理端形态）通道不无限堆积，最终一致性由兜底任务保证。
        var received = new List<long>();
        await foreach (var documentId in channel.ReadAllAsync(CancellationToken.None))
        {
            received.Add(documentId);
            if (received.Count == 2)
            {
                break;
            }
        }

        Assert.Equal([2L, 3L], received);
    }
}
