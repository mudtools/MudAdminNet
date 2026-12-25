using Mediator;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.DocumentLibrary.Events;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.DocumentLibrary.EventHandlers;

/// <summary>Outbox 提交后清理 OSS；删除端口幂等，失败向上抛出由 Outbox 重试。</summary>
[InboxHandler("DocumentLibrary.DocumentPurged.v1")]
public sealed partial class DocumentPurgedNotificationHandler(
    IDocumentFileStore fileStore,
    ILogger<DocumentPurgedNotificationHandler> logger) : INotificationHandler<DocumentPurgedEvent>
{
    public async ValueTask Handle(DocumentPurgedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            await fileStore.DeleteAsync(notification.OssId, cancellationToken);
        }
        catch (Exception exception)
        {
            Log.DeleteFailed(logger, exception, notification.DocumentId, notification.OssId);
            throw;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "彻底删除文档后清理 OSS 失败：documentId={DocumentId} ossId={OssId}")]
        public static partial void DeleteFailed(ILogger logger, Exception exception, long documentId, long ossId);
    }
}
