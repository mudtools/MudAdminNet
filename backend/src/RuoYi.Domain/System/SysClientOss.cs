using System.Text.RegularExpressions;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Domain.System;

/// <summary>
/// 系统授权表（sys_client；登录 grantType + clientid 校验）。
/// 规则串（授权类型/访问路径/IP 白名单）在库中以逗号拼接存储，归一化规则收敛在本聚合静态方法内
/// （源 SysClientServiceImpl 的 resolveRuleValue/normalizeAccessPath/parseRuleList）。
/// </summary>
public class SysClient : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>规则串分隔符（源 StringUtils.SEPARATOR）</summary>
    public const string RULE_SEPARATOR = ",";

    /// <summary>规则串输入分隔符（源 CLIENT_RULE_SEPARATOR_REGEX：逗号/分号/换行）</summary>
    private static readonly Regex RuleSplitter = new(@"[,;\r\n]+", RegexOptions.Compiled);

    /// <summary>通配访问路径</summary>
    public const string ACCESS_PATH_ALL = "/**";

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

    /// <summary>是否停用</summary>
    public bool IsDisabled => Status == SystemConstants.DISABLE;

    /// <summary>新增客户端（对应源 insertByBo：先归一化规则串再入库）</summary>
    public static SysClient Create(string? clientId, string? clientKey, string? clientSecret,
        string? grantType, List<string>? grantTypeList, string? deviceType, string? accessPath,
        List<string>? accessPathList, string? ipWhitelist, List<string>? ipWhitelistList,
        int? activeTimeout, int? timeout, string? status)
    {
        if (string.IsNullOrWhiteSpace(clientKey))
        {
            throw new DomainException("客户端key不能为空");
        }
        if (string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new DomainException("客户端秘钥不能为空");
        }

        return new SysClient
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
            Status = status ?? SystemConstants.NORMAL
        };
    }

    /// <summary>修改客户端（对应源 updateByBo；null 字段不参与变更，规则串重新归一化）</summary>
    public void UpdateDetails(string? clientId, string? clientKey, string? clientSecret,
        string? grantType, List<string>? grantTypeList, string? deviceType, string? accessPath,
        List<string>? accessPathList, string? ipWhitelist, List<string>? ipWhitelistList,
        int? activeTimeout, int? timeout, string? status)
    {
        if (clientKey is not null && string.IsNullOrWhiteSpace(clientKey))
        {
            throw new DomainException("客户端key不能为空");
        }
        if (clientSecret is not null && string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new DomainException("客户端秘钥不能为空");
        }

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
    }

    /// <summary>切换启停状态（源 updateClientStatus）</summary>
    public void ChangeStatus(string? status)
    {
        if (status is not null)
        {
            Status = status == SystemConstants.DISABLE ? SystemConstants.DISABLE : SystemConstants.NORMAL;
        }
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
        return string.Join(RULE_SEPARATOR, source);
    }

    /// <summary>访问路径归一化（源 normalizeAccessPath：* → /**，缺失前导斜杠补齐）</summary>
    public static string? NormalizeAccessPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var trimmed = path.Trim();
        if (trimmed is "*" or ACCESS_PATH_ALL)
        {
            return ACCESS_PATH_ALL;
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
}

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

    /// <summary>是否默认（0=是,1=否）</summary>
    public string? IsDefault { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext1 { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext2 { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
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