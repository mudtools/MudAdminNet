namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 发件箱中继角色：决定本宿主是否注册中继后台服务，以及抢租约的策略。
/// 矩阵由部署清单（各宿主 appsettings.json 的 Outbox:Relay:Mode）声明，
/// 四宿主至少一个 Primary，消费者覆盖由架构门禁核对。
/// </summary>
public enum OutboxRelayMode
{
    /// <summary>主中继：注册后台服务，正常抢占全部到期待派发行</summary>
    Primary = 0,

    /// <summary>故障转移：注册后台服务，仅接管租约已过期的行（Primary 失联后的兜底）</summary>
    Failover = 1,

    /// <summary>关闭中继：不注册后台服务，仅保留提交后立即派发</summary>
    Disabled = 2
}

/// <summary>
/// 中继角色选项（配置节 Outbox:Relay）。
/// </summary>
public sealed class OutboxRelayOptions
{
    /// <summary>中继角色；缺省按 Primary 处理（等价于旧共享布尔开启语义），宿主应在配置中显式声明</summary>
    public OutboxRelayMode Mode { get; set; } = OutboxRelayMode.Primary;
}
