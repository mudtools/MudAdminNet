using Mediator;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.AiKnowledge.Events;

/// <summary>
/// 索引请求通知处理器：只把文档号写入进程内通道，由执行端派发服务异步消费。
/// 不在请求线程执行索引，避免长任务阻塞上传/重跑响应。
/// </summary>
[InboxHandler("AiKnowledge.IndexRequest.v1")]
public sealed class AiKnowledgeIndexRequestHandler(AiKnowledgeIndexRequestChannel channel)
    : INotificationHandler<AiKnowledgeIndexRequestedEvent>
{
    public ValueTask Handle(AiKnowledgeIndexRequestedEvent notification, CancellationToken cancellationToken)
        => channel.EnqueueAsync(notification.DocumentId, cancellationToken);
}
