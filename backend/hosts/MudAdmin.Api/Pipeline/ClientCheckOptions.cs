namespace MudAdmin.Api.Pipeline;

/// <summary>
/// clientid 校验策略配置（auth-security-remediation-plan S4.2）：
/// 表示层策略，不进 Contracts。
/// </summary>
public sealed class ClientCheckOptions
{
    public const string SectionName = "ClientCheck";

    /// <summary>
    /// sys_client 策略读取失败（目录库抖动）时的行为：
    /// true（默认）= 放行并告警——认证/会话校验已前置，不因目录库抖动拒绝全部请求；
    /// false = 拒绝——配置了 IP 白名单的敏感 clientid 可收紧为 fail-closed。
    /// </summary>
    public bool FailOpen { get; set; } = true;
}