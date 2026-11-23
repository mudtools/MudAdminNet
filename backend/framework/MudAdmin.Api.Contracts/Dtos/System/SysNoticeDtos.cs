using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 通知公告视图对象（对应源 SysNoticeVo；createByName 由翻译管线回填）。
/// </summary>
public class SysNoticeVo
{
    /// <summary>公告ID</summary>
    public long NoticeId { get; set; }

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

    /// <summary>创建者</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建者账号（翻译回填，源 @Translation(USER_ID_TO_NAME, mapper = "createBy")）</summary>
    [Translation(TranslationType.UserIdToName, Mapper = nameof(CreateBy))]
    public string? CreateByName { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>通知公告业务对象（对应源 SysNoticeBo；列表筛选与新增/修改共用）</summary>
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

/// <summary>操作日志视图对象（对应源 SysOperLogVo；字段与实体同名同序）</summary>
public class SysOperLogVo
{
    /// <summary>日志主键</summary>
    public long OperId { get; set; }

    /// <summary>模块标题</summary>
    public string? Title { get; set; }

    /// <summary>业务类型（0其它 1新增 2修改 3删除）</summary>
    public int BusinessType { get; set; }

    /// <summary>方法名称</summary>
    public string? Method { get; set; }

    /// <summary>请求方式</summary>
    public string? RequestMethod { get; set; }

    /// <summary>操作类别（0其它 1后台用户 2手机端用户）</summary>
    public int OperatorType { get; set; }

    /// <summary>操作人员</summary>
    public string? OperName { get; set; }

    /// <summary>操作用户ID</summary>
    public long? UserId { get; set; }

    /// <summary>操作部门ID</summary>
    public long? DeptId { get; set; }

    /// <summary>部门名称</summary>
    public string? DeptName { get; set; }

    /// <summary>客户端</summary>
    public string? ClientKey { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>浏览器类型</summary>
    public string? Browser { get; set; }

    /// <summary>操作系统</summary>
    public string? Os { get; set; }

    /// <summary>请求URL</summary>
    public string? OperUrl { get; set; }

    /// <summary>主机地址</summary>
    public string? OperIp { get; set; }

    /// <summary>操作地点</summary>
    public string? OperLocation { get; set; }

    /// <summary>请求参数</summary>
    public string? OperParam { get; set; }

    /// <summary>返回参数</summary>
    public string? JsonResult { get; set; }

    /// <summary>操作状态（0正常 1异常）</summary>
    public int Status { get; set; }

    /// <summary>错误消息</summary>
    public string? ErrorMsg { get; set; }

    /// <summary>操作时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? OperTime { get; set; }

    /// <summary>消耗时间（毫秒）</summary>
    public long CostTime { get; set; }

    /// <summary>细粒度动作名（如"重置密码"）</summary>
    public string? Action { get; set; }

    /// <summary>目标对象类型</summary>
    public string? TargetType { get; set; }

    /// <summary>目标对象标识</summary>
    public string? TargetId { get; set; }

    /// <summary>W3C 追踪 ID（与 Serilog/OTLP 同源）</summary>
    public string? TraceId { get; set; }
}

/// <summary>操作日志业务对象（对应源 SysOperLogBo；businessTypes 为批量筛选）</summary>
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

    /// <summary>操作动作（模糊筛选）</summary>
    public string? Action { get; set; }

    /// <summary>追踪 ID（精确筛选）</summary>
    public string? TraceId { get; set; }
}

/// <summary>登录日志视图对象（对应源 SysLoginInfoVo）</summary>
public class SysLoginInfoVo
{
    /// <summary>访问ID</summary>
    public long InfoId { get; set; }

    /// <summary>用户账号</summary>
    public string? UserName { get; set; }

    /// <summary>客户端</summary>
    public string? ClientKey { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>登录状态（0正常 1异常）</summary>
    public string? Status { get; set; }

    /// <summary>登录IP地址</summary>
    public string? Ipaddr { get; set; }

    /// <summary>登录地点</summary>
    public string? LoginLocation { get; set; }

    /// <summary>浏览器类型</summary>
    public string? Browser { get; set; }

    /// <summary>操作系统</summary>
    public string? Os { get; set; }

    /// <summary>提示消息</summary>
    public string? Msg { get; set; }

    /// <summary>访问时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? LoginTime { get; set; }
}

/// <summary>登录日志业务对象（对应源 SysLoginInfoBo；列表筛选条件）</summary>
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
