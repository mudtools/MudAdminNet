namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 部署形态画像（配置节 <c>Deployment</c>）：把"系统被部署成什么样"变成可校验事实，
/// 供启动自检按形态追加规则（单机全功能 / 只有 Api 无执行端 / 多实例生产 / 公网演示站点）。
/// 与 <see cref="SchedulingOptions.ManageOnly"/> 等调度键互补：Profile 描述意图，调度键描述实现，
/// 自检负责断言两者一致（docs/需求说明-01-系统基础设施.md）。
/// </summary>
public sealed class DeploymentOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Deployment";

    /// <summary>单机全功能（默认）：Api + JobWorker 同机部署</summary>
    public const string SingleProfile = "Single";

    /// <summary>只起 Api：无执行端，调度类后台能力不会运行</summary>
    public const string ApiOnly = "ApiOnly";

    /// <summary>多实例生产：调度必须走 AdoJobStore 集群 + Redis 实例注册表 + RabbitMQ 广播</summary>
    public const string Cluster = "Cluster";

    /// <summary>公网演示站点：面向公网最小暴露，启动自检强制验证码/限流并提示独立部署</summary>
    public const string DemoProfile = "Demo";

    /// <summary>部署形态（Single / ApiOnly / Cluster / Demo；非法值按 Single 处理并在自检中告警）</summary>
    public string Profile { get; set; } = SingleProfile;

    /// <summary>是否为已知形态</summary>
    public static bool IsKnownProfile(string? profile)
        => profile is not null
           && (string.Equals(profile, SingleProfile, StringComparison.OrdinalIgnoreCase)
               || string.Equals(profile, ApiOnly, StringComparison.OrdinalIgnoreCase)
               || string.Equals(profile, Cluster, StringComparison.OrdinalIgnoreCase)
               || string.Equals(profile, DemoProfile, StringComparison.OrdinalIgnoreCase));
}
