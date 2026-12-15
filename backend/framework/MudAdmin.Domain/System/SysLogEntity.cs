namespace MudAdmin.Domain.System;

/// <summary>操作日志记录（sys_oper_log；@Log 异步事件落库）</summary>
public class SysOperLog
{
    /// <summary>日志主键</summary>
    public long OperId { get; set; }

    /// <summary>模块标题</summary>
    public string? Title { get; set; } = string.Empty;

    /// <summary>业务类型（0其它 1新增 2修改 3删除）</summary>
    public int BusinessType { get; set; }

    /// <summary>方法名称</summary>
    public string? Method { get; set; } = string.Empty;

    /// <summary>请求方式</summary>
    public string? RequestMethod { get; set; } = string.Empty;

    /// <summary>操作类别（0其它 1后台用户 2手机端用户）</summary>
    public int OperatorType { get; set; }

    /// <summary>操作人员</summary>
    public string? OperName { get; set; } = string.Empty;

    /// <summary>操作用户ID</summary>
    public long? UserId { get; set; }

    /// <summary>操作部门ID</summary>
    public long? DeptId { get; set; }

    /// <summary>部门名称</summary>
    public string? DeptName { get; set; } = string.Empty;

    /// <summary>客户端</summary>
    public string? ClientKey { get; set; } = string.Empty;

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; } = string.Empty;

    /// <summary>浏览器类型</summary>
    public string? Browser { get; set; } = string.Empty;

    /// <summary>操作系统</summary>
    public string? Os { get; set; } = string.Empty;

    /// <summary>请求URL</summary>
    public string? OperUrl { get; set; } = string.Empty;

    /// <summary>主机地址</summary>
    public string? OperIp { get; set; } = string.Empty;

    /// <summary>操作地点</summary>
    public string? OperLocation { get; set; } = string.Empty;

    /// <summary>请求参数</summary>
    public string? OperParam { get; set; } = string.Empty;

    /// <summary>返回参数</summary>
    public string? JsonResult { get; set; } = string.Empty;

    /// <summary>操作状态（0正常 1异常）</summary>
    public int Status { get; set; }

    /// <summary>错误消息</summary>
    public string? ErrorMsg { get; set; } = string.Empty;

    /// <summary>操作时间</summary>
    public DateTime? OperTime { get; set; }

    /// <summary>消耗时间（毫秒）</summary>
    public long CostTime { get; set; }

    /// <summary>细粒度动作名（如"重置密码""清空数据"）</summary>
    public string? Action { get; set; } = string.Empty;

    /// <summary>目标对象类型（如"用户""字典数据"）</summary>
    public string? TargetType { get; set; } = string.Empty;

    /// <summary>目标对象标识（路由参数原文，逗号分隔多 ID）</summary>
    public string? TargetId { get; set; } = string.Empty;

    /// <summary>W3C 追踪 ID（与 Serilog/OTLP 的 TraceId 同源）</summary>
    public string? TraceId { get; set; } = string.Empty;
}

/// <summary>系统访问记录（sys_login_info；登录成功/失败事件落库）</summary>
public class SysLoginInfo
{
    /// <summary>访问ID</summary>
    public long InfoId { get; set; }

    /// <summary>用户账号</summary>
    public string? UserName { get; set; } = string.Empty;

    /// <summary>客户端</summary>
    public string? ClientKey { get; set; } = string.Empty;

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; } = string.Empty;

    /// <summary>登录IP地址</summary>
    public string? Ipaddr { get; set; } = string.Empty;

    /// <summary>登录地点</summary>
    public string? LoginLocation { get; set; } = string.Empty;

    /// <summary>浏览器类型</summary>
    public string? Browser { get; set; } = string.Empty;

    /// <summary>操作系统</summary>
    public string? Os { get; set; } = string.Empty;

    /// <summary>登录状态（0正常 1异常）</summary>
    public string? Status { get; set; } = "0";

    /// <summary>提示消息</summary>
    public string? Msg { get; set; } = string.Empty;

    /// <summary>访问时间</summary>
    public DateTime? LoginTime { get; set; }
}

/// <summary>调度执行日志（sys_job_log；MudAdminJob 执行终态落库，无审计基类）</summary>
public class SysJobLog
{
    /// <summary>日志主键</summary>
    public long JobLogId { get; set; }

    /// <summary>任务名（Quartz JobKey.Name）</summary>
    public string? JobName { get; set; } = string.Empty;

    /// <summary>任务分组（Quartz JobKey.Group）</summary>
    public string? JobGroup { get; set; } = string.Empty;

    /// <summary>执行器名（JobDataMap executorName）</summary>
    public string? ExecutorName { get; set; } = string.Empty;

    /// <summary>任务参数</summary>
    public string? JobParams { get; set; } = string.Empty;

    /// <summary>执行状态（0成功 1失败）</summary>
    public string? Status { get; set; } = "0";

    /// <summary>日志类型（execution 执行终态 / misfire 错过触发的补偿留痕）</summary>
    public string? LogType { get; set; } = JobLogTypes.Execution;

    /// <summary>结果消息</summary>
    public string? JobMessage { get; set; } = string.Empty;

    /// <summary>异常摘要</summary>
    public string? ExceptionInfo { get; set; } = string.Empty;

    /// <summary>开始时间（UTC）</summary>
    public DateTime? StartTime { get; set; }

    /// <summary>结束时间（UTC）</summary>
    public DateTime? StopTime { get; set; }

    /// <summary>消耗时间（毫秒）</summary>
    public long CostTime { get; set; }

    /// <summary>misfire 结构化原因码（仅 log_type=misfire 有值；见 JobAuditTriggerListener）</summary>
    public string? MisfireReasonCode { get; set; }

    /// <summary>本调度进程内该触发器累计 misfire 次数（仅 misfire 行有值）</summary>
    public int? MisfireCount { get; set; }

    /// <summary>最近一次 misfire 时间（UTC，仅 misfire 行有值）</summary>
    public DateTime? LastMisfireTime { get; set; }
}

/// <summary>调度日志类型（sys_job_log.log_type）</summary>
public static class JobLogTypes
{
    /// <summary>执行终态（MudAdminJob 成功/失败/取消）</summary>
    public const string Execution = "execution";

    /// <summary>错过触发的补偿留痕（JobAuditTriggerListener）</summary>
    public const string Misfire = "misfire";
}