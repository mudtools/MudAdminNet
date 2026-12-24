using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Domain.AI;

/// <summary>
/// Text2SQL 数据源（sys_ai_data_source）：管理端登记的只读查询目标。
/// <para>
/// 连接密钥列加密存储，任何读取路径都不得回传明文；运行期仅允许 SELECT，且网络型数据源
/// 必须落在公网（防 SSRF）。<see cref="ReadOnly"/> 是工具侧硬门禁：非只读数据源一律拒绝执行。
/// </para>
/// </summary>
public class SysAiDataSource : AuditableEntity
{
    /// <summary>数据源名称最大长度</summary>
    public const int MaxNameLength = 100;

    /// <summary>供应商标识最大长度</summary>
    public const int MaxProviderLength = 50;

    /// <summary>密文列长度（AES + Base64 膨胀后留余量）</summary>
    public const int MaxConnectionSecretLength = 4_000;

    /// <summary>支持的提供者（全小写规范值）</summary>
    public static IReadOnlySet<string> Providers { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "sqlite", "mysql", "postgresql", "sqlserver" };

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>数据源名称（管理端展示）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>提供者（sqlite/mysql/postgresql/sqlserver）</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>连接串/凭证（列加密；接口永不回明文，空值表示保持原值）</summary>
    [EncryptField(Algorithm = EncryptAlgorithm.Aes)]
    public string? ConnectionSecret { get; set; }

    /// <summary>是否只读目标；false 时 query_sql 拒绝执行</summary>
    public bool ReadOnly { get; set; } = true;

    /// <summary>是否启用；停用后不参与解析</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>新增数据源（主键由调用方按雪花生成或留 0 交审计 AOP）</summary>
    public static SysAiDataSource Create(string? name, string? provider, string? connectionSecret,
        bool readOnly = true, bool enabled = true)
    {
        var normalizedProvider = NormalizeProvider(provider);
        ValidateName(name);
        ValidateSecret(normalizedProvider, connectionSecret);

        return new SysAiDataSource
        {
            Name = name!.Trim(),
            Provider = normalizedProvider,
            ConnectionSecret = connectionSecret!.Trim(),
            ReadOnly = readOnly,
            Enabled = enabled
        };
    }

    /// <summary>
    /// 修改数据源：名称/提供者必填；<paramref name="connectionSecret"/> 为 null 或空白表示保持原值。
    /// </summary>
    public void UpdateDetails(string? name, string? provider, string? connectionSecret, bool? readOnly = null,
        bool? enabled = null)
    {
        var nextProvider = NormalizeProvider(provider);
        ValidateName(name);
        if (!string.IsNullOrWhiteSpace(connectionSecret))
        {
            ValidateSecret(nextProvider, connectionSecret);
            ConnectionSecret = connectionSecret.Trim();
        }

        Name = name!.Trim();
        Provider = nextProvider;
        if (readOnly.HasValue)
        {
            ReadOnly = readOnly.Value;
        }
        if (enabled.HasValue)
        {
            Enabled = enabled.Value;
        }
    }

    /// <summary>提供者归一化：大小写不敏感，落库统一小写；非法值直接拒绝。</summary>
    public static string NormalizeProvider(string? provider)
    {
        var value = provider?.Trim().ToLowerInvariant() ?? string.Empty;
        return Providers.Contains(value)
            ? value
            : throw new DomainException("数据源提供者仅支持 sqlite、mysql、postgresql、sqlserver");
    }

    private static void ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("数据源名称不能为空");
        }
        if (name.Trim().Length > MaxNameLength)
        {
            throw new DomainException($"数据源名称不能超过 {MaxNameLength} 个字符");
        }
    }

    /// <summary>无凭证即拒绝：连接密钥必填；网络型数据源还必须在连接串中显式携带账号与口令。</summary>
    private static void ValidateSecret(string provider, string? connectionSecret)
    {
        if (string.IsNullOrWhiteSpace(connectionSecret))
        {
            throw new DomainException("数据源连接凭证不能为空");
        }
        if (connectionSecret.Trim().Length > MaxConnectionSecretLength)
        {
            throw new DomainException($"数据源连接凭证不能超过 {MaxConnectionSecretLength} 个字符");
        }

        // SQLite 为本地文件库，无账号体系；其余网络库禁止无凭证连接（防止越权访问共享实例）。
        if (string.Equals(provider, "sqlite", StringComparison.Ordinal))
        {
            return;
        }

        var text = connectionSecret;
        var hasUser = Regex.IsMatch(text,
            @"(^|;)\s*(user\s*id|uid|username)\s*=", RegexOptions.IgnoreCase);
        var hasPassword = Regex.IsMatch(text,
            @"(^|;)\s*(password|pwd)\s*=\s*[^;\s]+", RegexOptions.IgnoreCase);
        if (!hasUser || !hasPassword)
        {
            throw new DomainException("网络型数据源连接凭证必须包含账号与口令");
        }
    }
}
