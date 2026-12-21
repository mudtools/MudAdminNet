using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.OperLog;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>异步派发通道往返测试：入队的事件应能原样取出，供后台服务消费落库。</summary>
[Trait("Category", "Component")]
public class OperLogDispatcherTests
{
    [Fact]
    public async Task 入队后应能取出同一条事件()
    {
        var dispatcher = new OperLogDispatcher();
        var evt = new OperLogEvent(
            "标题", 1, "模块.方法", "POST", 1, "admin", 1, 1, "研发部", "pc", "pc",
            "Edge", "Windows", "/system/x", "10.0.0.1", null, "p", "r", 0, null, null, 5);

        Assert.True(dispatcher.TryEnqueue(evt));

        var got = await dispatcher.DequeueAsync(CancellationToken.None);
        Assert.Same(evt, got);
    }
}