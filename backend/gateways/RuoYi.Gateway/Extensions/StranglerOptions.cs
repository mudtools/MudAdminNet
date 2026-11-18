namespace RuoYi.Gateway;

/// <summary>
/// 分流配置（对应 docs §3.1 绞杀者模式）：
/// <c>Strangler:Modules</c> 按模块前缀配置目标栈；<c>Strangler:KillSwitch</c> 为 true 时全部回切 Java。
/// </summary>
public sealed class StranglerOptions
{
    /// <summary>Java 源端集群地址（如 http://127.0.0.1:8080/）</summary>
    public string JavaCluster { get; set; } = "http://127.0.0.1:8080/";

    /// <summary>.NET 新栈集群地址（如 http://127.0.0.1:5082/）</summary>
    public string DotNetCluster { get; set; } = "http://127.0.0.1:5082/";

    /// <summary>是否启用 .NET 栈（false 表示完全未切换，全部流量走 Java）</summary>
    public bool DotNetEnabled { get; set; } = true;

    /// <summary>紧急回切开关：true 时忽略模块配置，全部流量回 Java（docs §7.2 回切演练）</summary>
    public bool KillSwitch { get; set; }

    /// <summary>模块 → 目标栈（key 为路由前缀，如 "/demo"、"/system/user"）</summary>
    public Dictionary<string, TargetStack> Modules { get; set; } = [];

    /// <summary>外部切流覆盖文件（可选；reloadOnChange 热更新，运维无需改主配置/重启）</summary>
    public string? OverrideFile { get; set; }
}
