using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.DocumentLibrary.Events;

/// <summary>文档已彻底删除；Outbox 提交后按 OSS 标识幂等清理文件。</summary>
[EventType("Documents.DocumentPurged.v1")]
public sealed record DocumentPurgedEvent(long DocumentId, long OssId) : DomainEvent, IIntegrationEvent;
