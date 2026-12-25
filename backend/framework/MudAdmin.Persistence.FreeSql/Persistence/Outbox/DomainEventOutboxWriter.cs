using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 发件箱写入器（docs/需求说明-01-系统基础设施.md Outbox 章）：
/// 由根工作单元在 <c>uow.Commit</c> 之前调用，注入的 Scoped <see cref="IFreeSql"/>
/// 即当前事务代理，因此 Outbox 行与业务数据同事务提交/回滚。
/// 使用同步 API：<c>FreeSqlUnitOfWork.CommitAsync</c> 必须保持非 async（AsyncLocal 环境约束）。
/// </summary>
public sealed class DomainEventOutboxWriter(IFreeSql fsql)
{
    /// <summary>批量写入待派发事件，返回行主键（按入参顺序）</summary>
    public long[] Enqueue(IReadOnlyList<IDomainEvent> events)
    {
        if (events.Count == 0)
        {
            return [];
        }

        var now = DateTime.UtcNow;
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var entries = new List<DomainEventOutboxEntry>(events.Count);
        foreach (var domainEvent in events)
        {
            var (eventType, schemaVersion, payload) = DomainEventOutboxSerializer.Serialize(domainEvent);
            entries.Add(new DomainEventOutboxEntry
            {
                Id = SnowflakeId.NextId(),
                EventType = eventType,
                SchemaVersion = schemaVersion,
                Payload = payload,
                OccurredAt = domainEvent.OccurredOn,
                CreatedAt = now,
                Status = DomainEventOutboxEntry.Pending,
                RetryCount = 0,
                NextAttemptAtUnixMs = nowMs
            });
        }

        fsql.Insert(entries).ExecuteAffrows();
        MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxEnqueued(entries.Count);
        return entries.Select(entry => entry.Id).ToArray();
    }
}
