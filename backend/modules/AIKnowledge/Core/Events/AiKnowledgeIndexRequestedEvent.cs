using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Events;

/// <summary>
/// 知识文档已进入待索引状态（上传 / 导入 / 重跑）：由聚合根在落库前登记，
/// 经发件箱随事务提交派发，用于即时触发索引；Job 兜底仍会扫描滞留文档。
/// </summary>
[EventType("AiKnowledge.IndexRequested.v1")]
public sealed record AiKnowledgeIndexRequestedEvent(long DocumentId) : DomainEvent, IIntegrationEvent;
