using RuoYi.Infrastructure.Persistence.UnitOfWork;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Infrastructure.Persistence;

/// <summary>
/// 聚合事件登记门面（aggregate-event-registry-plan §3.1）：
/// 仓储写库成功后调用 <see cref="MarkSaved"/> 登记聚合，无需构造注入 IUnitOfWork；
/// 无事务环境（非事务命令/查询/提交后消费者）时为空操作。
/// </summary>
public static class AggregateEvents
{
    /// <summary>登记已保存的聚合，其领域事件由根事务提交后统一派发</summary>
    public static void MarkSaved(IAggregateRoot aggregate)
        => AggregateEventRegistry.Current?.Track(aggregate);
}
