using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.OrgSync.Domain;

/// <summary>
/// 同步源聚合（org_sync_source）。
/// 一个接入方一条记录，凭据加密存储；scope_config 为 JSON，保存同步开关与可选部门范围。
/// </summary>
public class OrgSyncSource : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>source 长度上限（同一外部平台的多企业区分键）</summary>
    public const int MaxSourceLength = 32;

    /// <summary>keyName 长度上限（配置项后缀名，便于人读）</summary>
    public const int MaxKeyNameLength = 32;

    /// <summary>displayName 长度上限</summary>
    public const int MaxDisplayNameLength = 64;

    /// <summary>
    /// appId / appSecret 明文长度上限（对外校验口径）。
    /// </summary>
    public const int MaxCredentialPlainTextLength = 256;

    /// <summary>
    /// 凭据密文列宽：AES + Base64 会明显膨胀，需留足余量（与 sys_client 等既有加密列一致取 1000）。
    /// </summary>
    public const int MaxCredentialLength = 1000;

    /// <summary>scope_config JSON 长度上限</summary>
    public const int MaxScopeConfigLength = 2048;

    /// <summary>启用标记（1启用 0停用）</summary>
    public const string EnabledFlag = "1";

    /// <summary>停用标记（1启用 0停用）</summary>
    public const string DisabledFlag = "0";

    /// <summary>记录主键</summary>
    public long Id { get; set; }

    /// <summary>带源标识（同平台多企业必须不同）</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>配置项后缀名</summary>
    public string KeyName { get; set; } = string.Empty;

    /// <summary>显示名称</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>应用 appId（加密存储）</summary>
    [EncryptField]
    public string AppId { get; set; } = string.Empty;

    /// <summary>应用 appSecret（加密存储）</summary>
    [EncryptField]
    public string AppSecret { get; set; } = string.Empty;

    /// <summary>是否启用（1启用 0停用）</summary>
    public string Enabled { get; set; } = EnabledFlag;

    /// <summary>是否同步部门树</summary>
    public bool SyncDepts { get; set; } = true;

    /// <summary>是否同步用户</summary>
    public bool SyncUsers { get; set; } = true;

    /// <summary>同步范围 JSON（预留部门范围/字段映射）</summary>
    public string? ScopeConfig { get; set; }

    public static OrgSyncSource Create(string source, string keyName, string displayName,
        string appId, string appSecret, bool enabled, bool syncDepts, bool syncUsers, string? scopeConfig)
    {
        ValidateSource(source);
        if (string.IsNullOrWhiteSpace(keyName) || keyName.Length > MaxKeyNameLength)
        {
            throw new DomainException($"配置项后缀名必填且不超过 {MaxKeyNameLength} 字");
        }
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > MaxDisplayNameLength)
        {
            throw new DomainException($"显示名称必填且不超过 {MaxDisplayNameLength} 字");
        }
        if (string.IsNullOrWhiteSpace(appId) || appId.Length > MaxCredentialPlainTextLength ||
            string.IsNullOrWhiteSpace(appSecret) || appSecret.Length > MaxCredentialPlainTextLength)
        {
            throw new DomainException($"应用凭据必填且单项不超过 {MaxCredentialPlainTextLength} 字");
        }
        if (scopeConfig is { Length: > MaxScopeConfigLength })
        {
            throw new DomainException($"同步范围配置不超过 {MaxScopeConfigLength} 字");
        }

        return new OrgSyncSource
        {
            Source = source.Trim(),
            KeyName = keyName.Trim(),
            DisplayName = displayName.Trim(),
            AppId = appId,
            AppSecret = appSecret,
            Enabled = enabled ? EnabledFlag : DisabledFlag,
            SyncDepts = syncDepts,
            SyncUsers = syncUsers,
            ScopeConfig = string.IsNullOrWhiteSpace(scopeConfig) ? null : scopeConfig
        };
    }

    /// <summary>更新凭据（密钥只允许经部署注入更新，不允许日志输出）</summary>
    public void UpdateCredentials(string appId, string appSecret)
    {
        if (string.IsNullOrWhiteSpace(appId) || appId.Length > MaxCredentialPlainTextLength ||
            string.IsNullOrWhiteSpace(appSecret) || appSecret.Length > MaxCredentialPlainTextLength)
        {
            throw new DomainException($"应用凭据必填且单项不超过 {MaxCredentialPlainTextLength} 字");
        }
        AppId = appId;
        AppSecret = appSecret;
    }

    /// <summary>启用 / 停用</summary>
    public void SetEnabled(bool enabled) => Enabled = enabled ? EnabledFlag : DisabledFlag;

    /// <summary>更新同步开关与范围配置</summary>
    public void SetScopes(bool syncDepts, bool syncUsers, string? scopeConfig)
    {
        if (scopeConfig is { Length: > MaxScopeConfigLength })
        {
            throw new DomainException($"同步范围配置不超过 {MaxScopeConfigLength} 字");
        }
        SyncDepts = syncDepts;
        SyncUsers = syncUsers;
        ScopeConfig = string.IsNullOrWhiteSpace(scopeConfig) ? null : scopeConfig;
    }

    /// <summary>是否为启用状态</summary>
    public bool IsEnabled => Enabled == EnabledFlag;

    /// <summary>Provider 归属判定：source 前缀与 provider 编码一致</summary>
    public bool CanHandle(string providerCode)
        => Source.StartsWith(providerCode + ":", StringComparison.Ordinal) ||
           Source.Equals(providerCode, StringComparison.Ordinal);

    private static void ValidateSource(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new DomainException("带源标识不能为空");
        }
        if (source.Length > MaxSourceLength)
        {
            throw new DomainException($"带源标识不超过 {MaxSourceLength} 字");
        }
        if (source.Contains(' ') || source.Any(char.IsUpper))
        {
            throw new DomainException("带源标识只能包含小写字母、数字、冒号与下划线");
        }
    }
}
