using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Domain.System;

/// <summary>
/// 系统授权表（sys_client；登录 grantType + clientid 校验）。
/// 规则串（授权类型/访问路径/IP 白名单）在库中以逗号拼接存储，归一化规则收敛在本聚合静态方法内
/// （源 SysClientServiceImpl 的 resolveRuleValue/normalizeAccessPath/parseRuleList）。
/// </summary>
public partial class SysClient : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>规则串分隔符（源 StringUtils.SEPARATOR）</summary>
    public const string RuleSeparator = ",";

    /// <summary>规则串输入分隔符（源 CLIENT_RULE_SEPARATOR_REGEX：逗号/分号/换行）</summary>
    private static readonly Regex RuleSplitter = GetRuleSplitter();

    /// <summary>通配访问路径</summary>
    public const string AccessPathAll = "/**";

    /// <summary>访问路径规则串上限（跨库兼容：SQL Server NVARCHAR≤4000、Oracle NVARCHAR2 标准模式≤2000 字符，统一取 2000）</summary>
    public const int MaxAccessPathLength = 2000;

    /// <summary>id</summary>
    public long Id { get; set; }

    /// <summary>客户端id</summary>
    public string? ClientId { get; set; }

    /// <summary>客户端key</summary>
    public string? ClientKey { get; set; }

    /// <summary>客户端秘钥</summary>
    public string? ClientSecret { get; set; }

    /// <summary>授权类型（逗号分隔，如 password,social）</summary>
    public string? GrantType { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>允许访问路径</summary>
    public string? AccessPath { get; set; }

    /// <summary>IP白名单</summary>
    public string? IpWhitelist { get; set; }

    /// <summary>token活跃超时时间（秒）</summary>
    public int? ActiveTimeout { get; set; } = 1800;

    /// <summary>token固定超时（秒）</summary>
    public int? Timeout { get; set; } = 604800;

    /// <summary>状态（0正常 1停用）</summary>
    public string? Status { get; set; } = "0";

    /// <summary>客户端所属域（admin/biz）</summary>
    public string Domain { get; set; } = SysMenuDomains.Admin;

    /// <summary>支持的最低客户端版本（可空，由主控登录策略消费）</summary>
    public string? MinClientVersion { get; set; }

    /// <summary>是否停用</summary>
    public bool IsDisabled => Status == SystemConstants.Disable;

    /// <summary>新增客户端（先归一化规则串再入库）</summary>
    public static SysClient Create(string? clientId, string? clientKey, string? clientSecret,
        string? grantType, List<string>? grantTypeList, string? deviceType, string? accessPath,
        List<string>? accessPathList, string? ipWhitelist, List<string>? ipWhitelistList,
        int? activeTimeout, int? timeout, string? status, string? domain = null, string? minClientVersion = null)
    {
        if (string.IsNullOrWhiteSpace(clientKey))
        {
            throw new DomainException("客户端key不能为空");
        }
        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new DomainException("客户端秘钥不能为空");
        }

        var entity = new SysClient
        {
            ClientId = clientId,
            ClientKey = clientKey,
            ClientSecret = clientSecret,
            GrantType = ResolveRules(grantType, grantTypeList, NormalizeRule),
            DeviceType = deviceType,
            AccessPath = ResolveRules(accessPath, accessPathList, NormalizeAccessPath),
            IpWhitelist = ResolveRules(ipWhitelist, ipWhitelistList, NormalizeRule),
            ActiveTimeout = activeTimeout ?? 1800,
            Timeout = timeout ?? 604800,
            Status = status ?? SystemConstants.Normal,
            Domain = NormalizeDomain(domain),
            MinClientVersion = minClientVersion
        };
        EnsureAccessPathLength(entity.AccessPath);
        entity.RaisePolicyChanged();
        return entity;
    }

    /// <summary>修改客户端（null 字段不参与变更，规则串重新归一化）</summary>
    public void UpdateDetails(string? clientId, string? clientKey, string? clientSecret,
        string? grantType, List<string>? grantTypeList, string? deviceType, string? accessPath,
        List<string>? accessPathList, string? ipWhitelist, List<string>? ipWhitelistList,
        int? activeTimeout, int? timeout, string? status, string? domain = null, string? minClientVersion = null,
        bool minClientVersionSpecified = false)
    {
        if (clientKey is not null && string.IsNullOrWhiteSpace(clientKey))
        {
            throw new DomainException("客户端key不能为空");
        }
        if (clientSecret is not null && string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new DomainException("客户端秘钥不能为空");
        }

        var previousClientId = ClientId;
        if (clientId is not null)
        {
            ClientId = clientId;
        }
        if (clientKey is not null)
        {
            ClientKey = clientKey;
        }
        if (clientSecret is not null)
        {
            ClientSecret = clientSecret;
        }
        if (grantType is not null || grantTypeList is not null)
        {
            GrantType = ResolveRules(grantType, grantTypeList, NormalizeRule);
        }
        if (deviceType is not null)
        {
            DeviceType = deviceType;
        }
        if (accessPath is not null || accessPathList is not null)
        {
            AccessPath = ResolveRules(accessPath, accessPathList, NormalizeAccessPath);
        }
        if (ipWhitelist is not null || ipWhitelistList is not null)
        {
            IpWhitelist = ResolveRules(ipWhitelist, ipWhitelistList, NormalizeRule);
        }
        if (activeTimeout.HasValue)
        {
            ActiveTimeout = activeTimeout.Value;
        }
        if (timeout.HasValue)
        {
            Timeout = timeout.Value;
        }
        if (status is not null)
        {
            Status = status;
        }
        if (domain is not null)
        {
            Domain = NormalizeDomain(domain);
        }
        if (minClientVersionSpecified)
        {
            MinClientVersion = minClientVersion;
        }
        EnsureAccessPathLength(AccessPath);
        RaisePolicyChanged(previousClientId);
    }

    /// <summary>切换启停状态（源 updateClientStatus）</summary>
    public void ChangeStatus(string? status)
    {
        if (status is not null)
        {
            Status = status == SystemConstants.Disable ? SystemConstants.Disable : SystemConstants.Normal;
            RaisePolicyChanged();
        }
    }

    /// <summary>标记逻辑删除，供仓储提交后清除该客户端的运行期策略。</summary>
    public void MarkDeleted() => RaisePolicyChanged();

    private void RaisePolicyChanged(string? previousClientId = null)
    {
        var clientIds = new[] { previousClientId, ClientId }
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (clientIds.Length > 0)
        {
            RaiseDomainEvent(new SysClientPolicyChangedEvent(clientIds));
        }
    }

    private static void EnsureAccessPathLength(string? accessPath)
    {
        if (accessPath is { Length: > MaxAccessPathLength })
        {
            throw new DomainException($"访问路径规则串不能超过 {MaxAccessPathLength} 个字符");
        }
    }

    private static string NormalizeDomain(string? domain)
    {
        var normalized = domain ?? SysMenuDomains.Admin;
        if (normalized is not (SysMenuDomains.Admin or SysMenuDomains.Biz))
        {
            throw new DomainException("客户端所属域非法");
        }
        return normalized;
    }

    /// <summary>规则串拆分（源 parseRuleList：逗号/分号/换行，去空去重）</summary>
    public static List<string> SplitRules(string? value, Func<string, string?>? normalizer = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var result = new List<string>();
        foreach (var item in RuleSplitter.Split(value))
        {
            var trimmed = (normalizer ?? NormalizeRule)(item);
            if (!string.IsNullOrEmpty(trimmed) && !result.Contains(trimmed))
            {
                result.Add(trimmed);
            }
        }
        return result;
    }

    /// <summary>规则串归一化（源 resolveRuleValue：优先原始串，其次列表；统一逗号拼接）</summary>
    public static string? ResolveRules(string? rawValue, List<string>? listValue, Func<string, string?> normalizer)
    {
        var source = rawValue is not null ? SplitRules(rawValue, normalizer) : NormalizeAll(listValue, normalizer);
        if (source.Count == 0)
        {
            return listValue is not null || rawValue is not null ? string.Empty : null;
        }
        return string.Join(RuleSeparator, source);
    }

    /// <summary>访问路径归一化（源 normalizeAccessPath：* → /**，缺失前导斜杠补齐）</summary>
    public static string? NormalizeAccessPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var trimmed = path.Trim();
        if (trimmed is "*" or AccessPathAll)
        {
            return AccessPathAll;
        }
        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }

    /// <summary>通用规则归一化（去空白）</summary>
    public static string? NormalizeRule(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> NormalizeAll(List<string>? values, Func<string, string?> normalizer)
    {
        if (values is null)
        {
            return [];
        }

        var result = new List<string>();
        foreach (var value in values)
        {
            var normalized = normalizer(value);
            if (!string.IsNullOrEmpty(normalized) && !result.Contains(normalized))
            {
                result.Add(normalized);
            }
        }
        return result;
    }

    [GeneratedRegex(@"[,;\r\n]+", RegexOptions.Compiled)]
    private static partial Regex GetRuleSplitter();
}

/// <summary>客户端策略已变更；仅在根事务提交后消费，避免旧策略回填到新缓存。</summary>
[EventType("Platform.SysClientPolicyChanged.v1")]
public sealed record SysClientPolicyChangedEvent(IReadOnlyList<string> ClientIds) : DomainEvent;

/// <summary>OSS对象存储表（sys_oss）</summary>
public class SysOss
{
    /// <summary>对象存储主键</summary>
    public long OssId { get; set; }

    /// <summary>文件名</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>原名</summary>
    public string OriginalName { get; set; } = string.Empty;

    /// <summary>文件后缀名</summary>
    public string? FileSuffix { get; set; }

    /// <summary>URL地址</summary>
    public string? Url { get; set; }

    /// <summary>创建者</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新者</summary>
    public long? UpdateBy { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>服务商</summary>
    public string? Service { get; set; }
}

/// <summary>OSS配置表（sys_oss_config；多配置 keyed DI 承载）</summary>
public class SysOssConfig : LogicalDeleteEntity
{
    /// <summary>主键</summary>
    public long OssConfigId { get; set; }

    /// <summary>配置key</summary>
    public string? ConfigKey { get; set; }

    /// <summary>accessKey</summary>
    public string? AccessKey { get; set; }

    /// <summary>secretKey</summary>
    public string? SecretKey { get; set; }

    /// <summary>桶名称</summary>
    public string? BucketName { get; set; }

    /// <summary>前缀</summary>
    public string? Prefix { get; set; }

    /// <summary>域名</summary>
    public string? Domain { get; set; }

    /// <summary>端点</summary>
    public string? Endpoint { get; set; }

    /// <summary>是否https（Y=是,N=否）</summary>
    public string? IsHttps { get; set; }

    /// <summary>区域</summary>
    public string? Region { get; set; }

    /// <summary>桶权限类型（0=private 1=public 2=custom；对应列 access_policy）</summary>
    public string? AccessPolicy { get; set; } = "1";

    /// <summary>是否默认配置（Y=是,N=否；对应列 status）</summary>
    public string? Status { get; set; } = SystemConstants.No;

    /// <summary>扩展字段</summary>
    public string? Ext1 { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext2 { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否为默认配置（源 status：Y=默认 N=非默认）</summary>
    public bool IsDefault => Status == SystemConstants.Yes;

    /// <summary>
    /// 新增配置：配置 key 唯一由用例校验
    /// 前缀/域/扩展/备注空值统一落空串（源 updateByBo 的 set 空串语义）。
    /// </summary>
    public static SysOssConfig Create(string? configKey, string? accessKey, string? secretKey, string? bucketName,
        string? prefix, string? domain, string? endpoint, string? isHttps, string? region, string? status,
        string? ext1, string? ext2, string? remark)
    {
        if (string.IsNullOrWhiteSpace(configKey))
        {
            throw new DomainException("配置key不能为空");
        }

        return new SysOssConfig
        {
            ConfigKey = configKey,
            AccessKey = accessKey,
            SecretKey = secretKey,
            BucketName = bucketName,
            Prefix = prefix ?? string.Empty,
            Domain = domain ?? string.Empty,
            Endpoint = endpoint,
            IsHttps = isHttps ?? SystemConstants.No,
            Region = region ?? string.Empty,
            Status = status ?? SystemConstants.No,
            Ext1 = ext1 ?? string.Empty,
            Ext2 = ext2 ?? string.Empty,
            Remark = remark ?? string.Empty
        };
    }

    /// <summary>修改配置（null 字段不参与变更）</summary>
    public void UpdateDetails(string? configKey, string? accessKey, string? secretKey, string? bucketName,
        string? prefix, string? domain, string? endpoint, string? isHttps, string? region, string? status,
        string? ext1, string? ext2, string? remark)
    {
        if (configKey is not null && string.IsNullOrWhiteSpace(configKey))
        {
            throw new DomainException("配置key不能为空");
        }

        if (configKey is not null)
        {
            ConfigKey = configKey;
        }
        if (accessKey is not null)
        {
            AccessKey = accessKey;
        }
        if (secretKey is not null)
        {
            SecretKey = secretKey;
        }
        if (bucketName is not null)
        {
            BucketName = bucketName;
        }
        if (prefix is not null)
        {
            Prefix = prefix;
        }
        if (domain is not null)
        {
            Domain = domain;
        }
        if (endpoint is not null)
        {
            Endpoint = endpoint;
        }
        if (isHttps is not null)
        {
            IsHttps = isHttps;
        }
        if (region is not null)
        {
            Region = region;
        }
        if (status is not null)
        {
            Status = status;
        }
        if (ext1 is not null)
        {
            Ext1 = ext1;
        }
        if (ext2 is not null)
        {
            Ext2 = ext2;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
    }

    /// <summary>标记为默认/非默认（源 updateOssConfigStatus 的单条更新部分）</summary>
    public void MarkDefault(bool isDefault)
    {
        Status = isDefault ? SystemConstants.Yes : SystemConstants.No;
    }
}

/// <summary>社会化关系表（sys_social）</summary>
public class SysSocial : LogicalDeleteEntity
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>平台+平台唯一id</summary>
    public string AuthId { get; set; } = string.Empty;

    /// <summary>用户来源</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>平台编号唯一id</summary>
    public string? OpenId { get; set; }

    /// <summary>登录账号</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>用户昵称</summary>
    public string? NickName { get; set; } = string.Empty;

    /// <summary>用户邮箱</summary>
    public string? Email { get; set; } = string.Empty;

    /// <summary>头像地址</summary>
    public string? Avatar { get; set; } = string.Empty;

    /// <summary>用户的授权令牌</summary>
    public string AccessToken { get; set; } = string.Empty;

    /// <summary>用户的授权令牌的有效期，部分平台可能没有</summary>
    public int? ExpireIn { get; set; }

    /// <summary>刷新令牌，部分平台可能没有</summary>
    public string? RefreshToken { get; set; }

    /// <summary>平台的授权信息，部分平台可能没有</summary>
    public string? AccessCode { get; set; }

    /// <summary>用户的 unionid</summary>
    public string? UnionId { get; set; }

    /// <summary>授予的权限，部分平台可能没有</summary>
    public string? Scope { get; set; }

    /// <summary>个别平台的授权信息，部分平台可能没有</summary>
    public string? TokenType { get; set; }

    /// <summary>id token，部分平台可能没有</summary>
    public string? IdToken { get; set; }

    /// <summary>小米平台用户的附带属性，部分平台可能没有</summary>
    public string? MacAlgorithm { get; set; }

    /// <summary>小米平台用户的附带属性，部分平台可能没有</summary>
    public string? MacKey { get; set; }

    /// <summary>用户的授权code，部分平台可能没有</summary>
    public string? Code { get; set; }

    /// <summary>Twitter平台用户的附带属性，部分平台可能没有</summary>
    public string? OauthToken { get; set; }

    /// <summary>Twitter平台用户的附带属性，部分平台可能没有</summary>
    public string? OauthTokenSecret { get; set; }
}