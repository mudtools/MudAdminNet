namespace MudAdmin.Api.Pipeline;

/// <summary>
/// clientid 校验策略配置（docs/需求说明-02-组织机构权限架构.md）：
/// 表示层策略，不进 Contracts。
/// </summary>
public sealed class ClientCheckOptions
{
    public const string SectionName = "ClientCheck";

    /// <summary>
    /// sys_client 策略读取失败（目录库抖动）时的行为：
    /// false（默认）= 拒绝并告警，避免 IP、入口域和路径限制失效；
    /// true = 应急时放行，仅应在明确接受策略校验缺口时启用。
    /// </summary>
    public bool FailOpen { get; set; }
}