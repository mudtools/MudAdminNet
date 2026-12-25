using Mediator;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.AiKnowledge.Events;

/// <summary>幂等消费文档中心导入事件；Inbox 与唯一索引共同防止重复创建知识文档。</summary>
[InboxHandler("AiKnowledge.DocumentImportRequest.v1")]
public sealed class DocumentImportToKnowledgeRequestedHandler(IMediator mediator)
    : INotificationHandler<DocumentImportToKnowledgeRequestedEvent>
{
    public async ValueTask Handle(DocumentImportToKnowledgeRequestedEvent notification,
        CancellationToken cancellationToken)
        => await mediator.Send(new ImportAiKnowledgeDocumentCommand(notification), cancellationToken);
}
