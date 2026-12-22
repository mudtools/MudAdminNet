using MudAdmin.Modules.AiKnowledge.Events;

namespace MudAdmin.Modules.AiKnowledge.Tests.Events;

public sealed class AiKnowledgeIndexRequestHandlerTests
{
    [Fact]
    public async Task 处理通知应只入队对应文档号()
    {
        var channel = new AiKnowledgeIndexRequestChannel();
        var handler = new AiKnowledgeIndexRequestHandler(channel);

        await handler.Handle(new AiKnowledgeIndexRequestedEvent(100), CancellationToken.None);

        var reader = channel.ReadAllAsync(CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(100, reader.Current);
    }

    [Fact]
    public async Task 重复通知应各自入队并由租约幂等去重()
    {
        var channel = new AiKnowledgeIndexRequestChannel();
        var handler = new AiKnowledgeIndexRequestHandler(channel);

        await handler.Handle(new AiKnowledgeIndexRequestedEvent(100), CancellationToken.None);
        await handler.Handle(new AiKnowledgeIndexRequestedEvent(100), CancellationToken.None);

        // 通道如实传递重复请求；重复执行由索引器 Claim 租约兜底，这里锁定通知侧不合并语义。
        var reader = channel.ReadAllAsync(CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(100, reader.Current);
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(100, reader.Current);
    }
}
