using Mediator;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.AiKnowledge.Events;

/// <summary>
/// 校对发布请求通知处理器：只把任务号写入进程内通道，由执行端派发服务异步消费。
/// 不在请求线程执行重分块，避免长任务阻塞发布响应；重复入队由任务抢占 CAS 幂等去重。
/// </summary>
[InboxHandler("AiKnowledge.OcrProofreadRequest.v1")]
public sealed class AiKnowledgeOcrProofreadRequestHandler(AiKnowledgeOcrProofreadRequestChannel channel)
    : INotificationHandler<AiKnowledgeOcrProofreadRequestedEvent>
{
    public ValueTask Handle(AiKnowledgeOcrProofreadRequestedEvent notification, CancellationToken cancellationToken)
        => channel.EnqueueAsync(notification.TaskId, cancellationToken);
}
