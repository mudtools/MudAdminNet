using MudAdmin.Api.Contracts.Messaging;

namespace MudAdmin.Platform.Messaging;

/// <summary>
/// 集成事件传输的空实现（默认注册）：不投递任何消息，领域事件仅进程内分发，零行为变化。
/// 接入真实 RabbitMQ / HTTP 投递时在 DI 中替换本注册即可（发件箱与业务代码不用改）。
/// </summary>
internal sealed class NullIntegrationEventTransport : IIntegrationEventTransport
{
    /// <summary>单例（无状态）</summary>
    public static readonly NullIntegrationEventTransport Instance = new();

    public Task PublishAsync(IntegrationEventEnvelope envelope, CancellationToken ct = default) => Task.CompletedTask;
}
