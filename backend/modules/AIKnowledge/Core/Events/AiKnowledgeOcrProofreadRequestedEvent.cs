using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Events;

/// <summary>
/// 校对发布任务已进入待执行状态（发布/恢复机器结果）：由聚合根在落库前登记，
/// 经发件箱随事务提交派发，用于即时触发增量重分块；Job 兜底仍会扫描滞留任务。
/// </summary>
[EventType("AiKnowledge.OcrProofreadRequested.v1")]
public sealed record AiKnowledgeOcrProofreadRequestedEvent(long TaskId) : DomainEvent, IIntegrationEvent;
