using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程连接器（flow_connector）：自动化节点出站 HTTP 调用的受控配置。
/// 约束（ADR-08）：仅 https、域名白名单、禁重定向；Header 受控白名单 + 模板变量；
/// 凭据类型只允许内置枚举，密钥以 <see cref="CredentialSecret"/> 加密存储，不落日志。
/// </summary>
public class FlowConnector : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>连接器编码（全局唯一）</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>连接器名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>基础地址（https；自动化动作可追加相对路径）</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>HTTP 方法（GET/POST/PUT/PATCH，默认 POST）</summary>
    public string Method { get; set; } = "POST";

    /// <summary>自定义 Header（JSON 数组 [{name,value}]，值支持 {{变量}} 模板）</summary>
    public string? Headers { get; set; }

    /// <summary>超时毫秒（上限见应用层校验）</summary>
    public int TimeoutMs { get; set; } = 10_000;

    /// <summary>失败重试次数</summary>
    public int RetryCount { get; set; }

    /// <summary>凭据类型（见 <see cref="WorkflowConnectorCredentialType"/>）</summary>
    public string CredentialType { get; set; } = WorkflowConnectorCredentialType.None;

    /// <summary>凭据密钥（API Key / Bearer Token / Basic user:password / HMAC 密钥；加密存储）</summary>
    [EncryptField(Algorithm = EncryptAlgorithm.Aes)]
    public string? CredentialSecret { get; set; }

    /// <summary>签名参数（JSON：algorithm/header/timestampHeader/nonceHeader，自定义签名脚本不允许）</summary>
    public string? Signature { get; set; }

    /// <summary>是否启用（0停用 1启用）</summary>
    public int Enabled { get; set; } = 1;

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>连接器凭据类型（内置枚举，不接受自定义实现）</summary>
public static class WorkflowConnectorCredentialType
{
    /// <summary>无凭据</summary>
    public const string None = "NONE";

    /// <summary>API Key（默认头 X-Api-Key）</summary>
    public const string ApiKey = "API_KEY";

    /// <summary>Authorization: Bearer</summary>
    public const string Bearer = "BEARER";

    /// <summary>Authorization: Basic（密钥格式 user:password）</summary>
    public const string Basic = "BASIC";

    /// <summary>HMAC-SHA256 请求签名（密钥 + 时间戳 + nonce 头）</summary>
    public const string Hmac = "HMAC";

    /// <summary>OAuth2 客户端凭据（预留；V1 不发起取 token 流程）</summary>
    public const string OAuth2Client = "OAUTH2_CLIENT";

    /// <summary>全部类型</summary>
    public static readonly string[] All = [None, ApiKey, Bearer, Basic, Hmac, OAuth2Client];
}
