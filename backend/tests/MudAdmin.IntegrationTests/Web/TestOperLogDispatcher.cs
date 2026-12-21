using Mediator;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.OperLog;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 测试用同步派发通道：入队即同步投递给注入的发布器，便于在调用后立即断言中间件产出的事件内容。
/// 仅用于测试，不承载真实异步语义。
/// </summary>
internal sealed class TestOperLogDispatcher(IPublisher publisher) : IOperLogDispatcher
{
    public bool TryEnqueue(OperLogEvent entry)
    {
        publisher.Publish(entry, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        return true;
    }

    public ValueTask<OperLogEvent> DequeueAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();
}