namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 集成事件标记（docs/ga-blockers-remediation-plan.md WP-E，方案 C）。
/// 实现该接口的领域事件除了进程内分发（Mediator <c>INotification</c>）外，
/// 还会由发件箱派发器经 <c>IIntegrationEventTransport</c> 投递给其它进程/系统；
/// 未实现该接口的领域事件只在进程内分发，不进入传输层（默认零行为变化）。
/// 放在 SharedKernel 而非 Contracts：领域层与模块领域事件都要能实现它，而领域层禁止依赖契约层。
/// </summary>
public interface IIntegrationEvent : IDomainEvent
{
    /// <summary>
    /// 跨进程主题名（缺省取类型短名）：作为传输层路由键与下游幂等键前缀，
    /// 改名等同契约变更，需与订阅方同步。
    /// </summary>
    string EventName => GetType().Name;
}
