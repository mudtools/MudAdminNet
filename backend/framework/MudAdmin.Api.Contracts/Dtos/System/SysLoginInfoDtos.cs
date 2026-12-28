using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>登录日志视图对象</summary>
public class SysLoginInfoVo
{
    /// <summary>访问ID</summary>
    [ExcelColumn("访问序号", Order = 1)]
    public long InfoId { get; set; }

    /// <summary>用户账号</summary>
    [ExcelColumn("用户账号", Order = 2)]
    public string? UserName { get; set; }

    /// <summary>客户端</summary>
    [ExcelColumn("客户端", Order = 3)]
    public string? ClientKey { get; set; }

    /// <summary>设备类型</summary>
    [ExcelColumn("设备类型", Order = 4, DictType = "sys_device_type")]
    public string? DeviceType { get; set; }

    /// <summary>登录状态（0正常 1异常）</summary>
    [ExcelColumn("登录状态", Order = 5, DictType = "sys_common_status")]
    public string? Status { get; set; }

    /// <summary>登录IP地址</summary>
    [ExcelColumn("登录地址", Order = 6)]
    public string? Ipaddr { get; set; }

    /// <summary>登录地点</summary>
    [ExcelColumn("登录地点", Order = 7)]
    public string? LoginLocation { get; set; }

    /// <summary>浏览器类型</summary>
    [ExcelColumn("浏览器", Order = 8)]
    public string? Browser { get; set; }

    /// <summary>操作系统</summary>
    [ExcelColumn("操作系统", Order = 9)]
    public string? Os { get; set; }

    /// <summary>提示消息</summary>
    [ExcelColumn("提示消息", Order = 10)]
    public string? Msg { get; set; }

    /// <summary>访问时间（yyyy-MM-dd HH:mm:ss）</summary>
    [ExcelColumn("访问时间", Order = 11)]
    public DateTime? LoginTime { get; set; }
}

/// <summary>登录日志业务对象（列表筛选条件）</summary>
public class SysLoginInfoBo
{
    /// <summary>访问ID</summary>
    public long? InfoId { get; set; }

    /// <summary>用户账号</summary>
    public string? UserName { get; set; }

    /// <summary>客户端</summary>
    public string? ClientKey { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>登录IP地址</summary>
    public string? Ipaddr { get; set; }

    /// <summary>登录状态</summary>
    public string? Status { get; set; }
}

/// <summary>账号解锁请求体</summary>
public class UnlockLoginAccountBody
{
    /// <summary>解锁账号</summary>
    public string? UserName { get; set; }
}
