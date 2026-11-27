using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 客户端视图对象（对应源 SysClientVo）。
/// grantType/accessPath/ipWhitelist 在库中以逗号拼接存储，VO 同时输出原始串与拆分后的列表（源 fillClientRuleFields）。
/// </summary>
public class SysClientVo
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>客户端id</summary>
    public string? ClientId { get; set; }

    /// <summary>客户端key</summary>
    public string? ClientKey { get; set; }

    /// <summary>客户端秘钥</summary>
    public string? ClientSecret { get; set; }

    /// <summary>授权类型（逗号分隔）</summary>
    public string? GrantType { get; set; }

    /// <summary>授权类型列表</summary>
    public List<string>? GrantTypeList { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>允许访问路径（逗号分隔）</summary>
    public string? AccessPath { get; set; }

    /// <summary>允许访问路径列表</summary>
    public List<string>? AccessPathList { get; set; }

    /// <summary>IP白名单（逗号分隔）</summary>
    public string? IpWhitelist { get; set; }

    /// <summary>IP白名单列表</summary>
    public List<string>? IpWhitelistList { get; set; }

    /// <summary>token活跃超时时间（秒）</summary>
    public int? ActiveTimeout { get; set; }

    /// <summary>token固定超时时间（秒）</summary>
    public int? Timeout { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>客户端所属域（admin/biz）</summary>
    public string Domain { get; set; } = "admin";

    /// <summary>支持的最低客户端版本</summary>
    public string? MinClientVersion { get; set; }
}

/// <summary>客户端业务对象（对应源 SysClientBo；新增/修改与列表筛选共用）</summary>
public class SysClientBo
{
    /// <summary>主键（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>客户端id</summary>
    public string? ClientId { get; set; }

    /// <summary>客户端key</summary>
    public string? ClientKey { get; set; }

    /// <summary>客户端秘钥</summary>
    public string? ClientSecret { get; set; }

    /// <summary>授权类型列表（源 @NotNull）</summary>
    public List<string>? GrantTypeList { get; set; }

    /// <summary>授权类型（逗号分隔，提交时优先于列表解析）</summary>
    public string? GrantType { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>允许访问路径</summary>
    public string? AccessPath { get; set; }

    /// <summary>允许访问路径列表</summary>
    public List<string>? AccessPathList { get; set; }

    /// <summary>IP白名单</summary>
    public string? IpWhitelist { get; set; }

    /// <summary>IP白名单列表</summary>
    public List<string>? IpWhitelistList { get; set; }

    /// <summary>token活跃超时时间（秒）</summary>
    public int? ActiveTimeout { get; set; }

    /// <summary>token固定超时时间（秒）</summary>
    public int? Timeout { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>客户端所属域（admin/biz；新增缺省为 admin）</summary>
    public string? Domain { get; set; }

    /// <summary>最低客户端版本是否由请求显式提供</summary>
    [JsonIgnore]
    public bool HasMinClientVersion { get; private set; }

    /// <summary>支持的最低客户端版本（可空）</summary>
    public string? MinClientVersion
    {
        get => _minClientVersion;
        set
        {
            _minClientVersion = value;
            HasMinClientVersion = true;
        }
    }

    private string? _minClientVersion;
}
