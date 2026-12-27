using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 通知公告视图对象（createByName 由翻译管线回填）。
/// </summary>
public class SysNoticeVo
{
    /// <summary>公告ID</summary>
    [ExcelColumn("公告序号", Order = 1)]
    public long NoticeId { get; set; }

    /// <summary>公告标题</summary>
    [ExcelColumn("公告标题", Order = 2)]
    public string? NoticeTitle { get; set; }

    /// <summary>公告类型（1通知 2公告）</summary>
    [ExcelColumn("公告类型", Order = 3, DictType = "sys_notice_type")]
    public string? NoticeType { get; set; }

    /// <summary>公告内容</summary>
    public string? NoticeContent { get; set; }

    /// <summary>公告状态（0正常 1关闭）</summary>
    [ExcelColumn("公告状态", Order = 4, DictType = "sys_notice_status")]
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建者</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建者账号（翻译回填，源 @Translation(USER_ID_TO_NAME, mapper = "createBy")）</summary>
    [Translation(TranslationType.UserIdToName, Mapper = nameof(CreateBy))]
    [ExcelColumn("创建者", Order = 5)]
    public string? CreateByName { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    [ExcelColumn("创建时间", Order = 6)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>通知公告业务对象（列表筛选与新增/修改共用）</summary>
public class SysNoticeBo
{
    /// <summary>公告ID（编辑必填）</summary>
    public long? NoticeId { get; set; }

    /// <summary>公告标题</summary>
    public string? NoticeTitle { get; set; }

    /// <summary>公告类型（1通知 2公告）</summary>
    public string? NoticeType { get; set; }

    /// <summary>公告内容</summary>
    public string? NoticeContent { get; set; }

    /// <summary>公告状态（0正常 1关闭）</summary>
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>操作日志视图对象（字段与实体同名同序）</summary>
public class SysOperLogVo
{
    /// <summary>日志主键</summary>
    [ExcelColumn("日志序号", Order = 1)]
    public long OperId { get; set; }

    /// <summary>模块标题</summary>
    [ExcelColumn("系统模块", Order = 2)]
    public string? Title { get; set; }

    /// <summary>业务类型（0其它 1新增 2修改 3删除）</summary>
    [ExcelColumn("操作类型", Order = 3, ReadConverterExp =
        "0=其它,1=新增,2=修改,3=删除,4=授权,5=导出,6=导入,7=强退,8=生成代码,9=清空数据")]
    public int BusinessType { get; set; }

    /// <summary>方法名称</summary>
    [ExcelColumn("操作方法", Order = 5)]
    public string? Method { get; set; }

    /// <summary>请求方式</summary>
    [ExcelColumn("请求方式", Order = 4)]
    public string? RequestMethod { get; set; }

    /// <summary>操作类别（0其它 1后台用户 2手机端用户）</summary>
    public int OperatorType { get; set; }

    /// <summary>操作人员</summary>
    [ExcelColumn("操作人员", Order = 6)]
    public string? OperName { get; set; }

    /// <summary>操作用户ID</summary>
    public long? UserId { get; set; }

    /// <summary>操作部门ID</summary>
    public long? DeptId { get; set; }

    /// <summary>部门名称</summary>
    [ExcelColumn("部门名称", Order = 7)]
    public string? DeptName { get; set; }

    /// <summary>客户端</summary>
    [ExcelColumn("来源终端", Order = 19)]
    public string? ClientKey { get; set; }

    /// <summary>设备类型</summary>
    [ExcelColumn("设备类型", Order = 20, DictType = "sys_device_type")]
    public string? DeviceType { get; set; }

    /// <summary>浏览器类型</summary>
    [ExcelColumn("浏览器", Order = 21)]
    public string? Browser { get; set; }

    /// <summary>操作系统</summary>
    [ExcelColumn("操作系统", Order = 22)]
    public string? Os { get; set; }

    /// <summary>请求URL</summary>
    [ExcelColumn("请求地址", Order = 8)]
    public string? OperUrl { get; set; }

    /// <summary>主机地址</summary>
    public string? OperIp { get; set; }

    /// <summary>操作地点</summary>
    [ExcelColumn("操作地点", Order = 9)]
    public string? OperLocation { get; set; }

    /// <summary>请求参数</summary>
    [ExcelColumn("请求参数", Order = 10)]
    public string? OperParam { get; set; }

    /// <summary>返回参数</summary>
    [ExcelColumn("返回参数", Order = 11)]
    public string? JsonResult { get; set; }

    /// <summary>操作状态（0正常 1异常）</summary>
    [ExcelColumn("状态", Order = 12, ReadConverterExp = "0=正常,1=异常")]
    public int Status { get; set; }

    /// <summary>错误消息</summary>
    [ExcelColumn("错误消息", Order = 13)]
    public string? ErrorMsg { get; set; }

    /// <summary>操作时间（yyyy-MM-dd HH:mm:ss）</summary>
    [ExcelColumn("操作时间", Order = 14)]
    public DateTime? OperTime { get; set; }

    /// <summary>消耗时间（毫秒）</summary>
    [ExcelColumn("消耗时间", Order = 15)]
    public long CostTime { get; set; }

    /// <summary>细粒度动作名（如"重置密码"）</summary>
    [ExcelColumn("操作动作", Order = 16)]
    public string? Action { get; set; }

    /// <summary>目标对象类型</summary>
    public string? TargetType { get; set; }

    /// <summary>目标对象标识</summary>
    public string? TargetId { get; set; }

    /// <summary>操作对象（类型:标识，仅导出列；接口响应不输出）</summary>
    [JsonIgnore]
    [ExcelColumn("操作对象", Order = 17)]
    public string? Target => string.IsNullOrEmpty(TargetType) ? TargetId
        : string.IsNullOrEmpty(TargetId) ? TargetType : $"{TargetType}:{TargetId}";

    /// <summary>C 追踪 ID（与 Serilog/OTLP 同源）</summary>
    [ExcelColumn("追踪ID", Order = 18)]
    public string? TraceId { get; set; }
}

/// <summary>操作日志业务对象（businessTypes 为批量筛选）</summary>
public class SysOperLogBo
{
    /// <summary>日志主键</summary>
    public long? OperId { get; set; }

    /// <summary>模块标题</summary>
    public string? Title { get; set; }

    /// <summary>业务类型</summary>
    public int? BusinessType { get; set; }

    /// <summary>业务类型集合（批量筛选）</summary>
    public int[]? BusinessTypes { get; set; }

    /// <summary>操作人员</summary>
    public string? OperName { get; set; }

    /// <summary>主机地址</summary>
    public string? OperIp { get; set; }

    /// <summary>操作状态</summary>
    public int? Status { get; set; }

    /// <summary>来源终端（客户端标识）</summary>
    public string? ClientKey { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>操作动作（模糊筛选）</summary>
    public string? Action { get; set; }

    /// <summary>追踪 ID（精确筛选）</summary>
    public string? TraceId { get; set; }
}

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
