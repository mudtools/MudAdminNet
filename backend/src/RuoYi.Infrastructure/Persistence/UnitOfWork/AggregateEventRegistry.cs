using RuoYi.SharedKernel.Domain;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 聚合事件环境注册表（aggregate-event-registry-plan §3）：
/// 仓储写库成功后经 <see cref="AggregateEvents.MarkSaved"/> 登记聚合，
/// 事务适配器在根事务期间把它挂到 AsyncLocal 环境槽，根提交后取出领域事件统一派发。
/// Scoped：同一请求作用域内共享；AsyncLocal 保证 async 续体切线程后仍可解析。
/// </summary>
public sealed class AggregateEventRegistry
{
    private static readonly AsyncLocal<AggregateEventRegistry?> Ambient = new();

    private readonly object _gate = new();
    private readonly List<IAggregateRoot> _tracked = [];

    /// <summary>当前作用域内处于根事务期间的注册表；不在事务期间为 null（无环境即不登记）</summary>
    public static AggregateEventRegistry? Current => Ambient.Value;

    /// <summary>安装环境值并返回外层值（只允许事务适配器调用）</summary>
    internal static AggregateEventRegistry? Install(AggregateEventRegistry registry)
    {
        var previous = Ambient.Value;
        Ambient.Value = registry;
        return previous;
    }

    /// <summary>恢复外层环境值（只允许事务适配器调用）</summary>
    internal static void Restore(AggregateEventRegistry? previous) => Ambient.Value = previous;

    /// <summary>登记聚合（同一实例去重）；仅供适配器与 AggregateEvents 门面调用</summary>
    internal void Track(IAggregateRoot aggregate)
    {
        lock (_gate)
        {
            if (!_tracked.Contains(aggregate))
            {
                _tracked.Add(aggregate);
                AggregateEventMetrics.OnTracked();
            }
        }
    }

    /// <summary>取走全部登记聚合的领域事件并清空登记表（根提交后调用）</summary>
    internal IReadOnlyList<IDomainEvent> TakeDomainEvents()
    {
        lock (_gate)
        {
            var events = _tracked.SelectMany(aggregate => aggregate.DomainEvents).ToArray();
            foreach (var aggregate in _tracked)
            {
                aggregate.ClearDomainEvents();
            }
            _tracked.Clear();
            return events;
        }
    }

    /// <summary>丢弃全部登记事件（回滚/析构兜底调用）</summary>
    internal void Discard()
    {
        lock (_gate)
        {
            var dropped = _tracked.Count;
            foreach (var aggregate in _tracked)
            {
                aggregate.ClearDomainEvents();
            }
            _tracked.Clear();
            if (dropped > 0)
            {
                AggregateEventMetrics.OnDiscarded(dropped);
            }
        }
    }
}
