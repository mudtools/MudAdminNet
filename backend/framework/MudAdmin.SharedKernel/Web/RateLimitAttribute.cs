namespace MudAdmin.SharedKernel.Web;

/// <summary>限流分区维度（DEFAULT / IP / CLUSTER，User 为本端补充）</summary>
public enum RateLimitPartition
{
    /// <summary>默认：登录用户优先，匿名退化为 IP</summary>
    Default = 0,

    /// <summary>按来源 IP 分区</summary>
    Ip = 1,

    /// <summary>按登录用户分区</summary>
    User = 2,

    /// <summary>集群级单桶（所有节点/用户共享同一计数）</summary>
    Cluster = 3,
}

/// <summary>
/// 接口限流标记。
/// 由 <c>RateLimitMiddleware</c> 在授权之后、端点执行之前统一拦截（docs/需求说明-01-系统基础设施.md 第 13 级），
/// 拒绝时返回 HTTP 200 + 业务错误体（与源端 ServiceException 一致）。
/// <para>
/// AttributeUsage 允许同一端点叠加多条特性，各自独立计数、任一超限即拒绝；
/// 用于共享账号这类「User 维度无法区分个体」的场景（如 User + Ip + Cluster 同时约束）。
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class RateLimitAttribute : Attribute
{
    /// <summary>默认提示文案（源端 @RateLimiter 默认 message）</summary>
    public const string DefaultMessage = "访问过于频繁，请稍候再试";

    public RateLimitAttribute()
    {
    }

    public RateLimitAttribute(int count, int seconds)
    {
        Count = count;
        Seconds = seconds;
    }

    /// <summary>窗口内最大次数</summary>
    public int Count { get; set; } = 100;

    /// <summary>窗口长度（秒）</summary>
    public int Seconds { get; set; } = 60;

    /// <summary>分区维度</summary>
    public RateLimitPartition Partition { get; set; } = RateLimitPartition.Default;

    /// <summary>超限提示文案</summary>
    public string Message { get; set; } = DefaultMessage;
}
