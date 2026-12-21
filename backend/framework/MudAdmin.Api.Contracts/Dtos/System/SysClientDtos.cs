using System.Text.Json.Serialization;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 客户端视图对象。
/// grantType/accessPath/ipWhitelist 在库中以逗号拼接存储，VO 同时输出原始串与拆分后的列表（源 fillClientRuleFields）。
/// </summary>
public class SysClientVo
{
    /// <summary>主键</summary>
    [ExcelColumn("id", Order = 1)]
    public long Id { get; set; }

    /// <summary>客户端id</summary>
    [ExcelColumn("客户端id", Order = 2)]
    public string? ClientId { get; set; }

    /// <summary>客户端key</summary>
    [ExcelColumn("客户端key", Order = 3)]
    public string? ClientKey { get; set; }

    /// <summary>客户端秘钥</summary>
    [ExcelColumn("客户端秘钥", Order = 4)]
    public string? ClientSecret { get; set; }

    /// <summary>授权类型（逗号分隔）</summary>
    [ExcelColumn("授权类型", Order = 5)]
    public string? GrantType { get; set; }

    /// <summary>授权类型列表</summary>
    public List<string>? GrantTypeList { get; set; }

    /// <summary>设备类型</summary>
    [ExcelColumn("设备类型", Order = 6)]
    public string? DeviceType { get; set; }

    /// <summary>允许访问路径（逗号分隔）</summary>
    [ExcelColumn("允许访问路径", Order = 7)]
    public string? AccessPath { get; set; }

    /// <summary>允许访问路径列表</summary>
    public List<string>? AccessPathList { get; set; }

    /// <summary>IP白名单（逗号分隔）</summary>
    [ExcelColumn("IP白名单", Order = 8)]
    public string? IpWhitelist { get; set; }

    /// <summary>IP白名单列表</summary>
    public List<string>? IpWhitelistList { get; set; }

    /// <summary>token活跃超时时间（秒）</summary>
    [ExcelColumn("token活跃超时时间", Order = 9)]
    public int? ActiveTimeout { get; set; }

    /// <summary>token固定超时时间（秒）</summary>
    [ExcelColumn("token固定超时时间", Order = 10)]
    public int? Timeout { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    [ExcelColumn("状态", Order = 11, ReadConverterExp = "0=正常,1=停用")]
    public string? Status { get; set; }

    /// <summary>客户端所属域（admin/biz）</summary>
    public string Domain { get; set; } = SysMenuDomains.Admin;

    /// <summary>支持的最低客户端版本</summary>
    public string? MinClientVersion { get; set; }
}

/// <summary>客户端业务对象（新增/修改与列表筛选共用）</summary>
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
