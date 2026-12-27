using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// 审计与调度日志域实体映射（操作日志/登录日志/调度日志与任务/模块种子）。列名/长度以源端 Schema 为准；主键均为应用侧雪花 ID（IsIdentity=false）。
/// </summary>
public sealed class SystemAuditEntityMappings : FreeSqlEntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        // ── 操作日志（无审计基类）───────────────────────────
        Map<SysOperLog>(fsql, "sys_oper_log", [], a =>
        {
            a.Property(p => p.OperId).Name("oper_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Title).Name("title").IsNullable(true).StringLength(50).Position(2);
            a.Property(p => p.BusinessType).Name("business_type").IsNullable(false).Position(3);
            a.Property(p => p.Method).Name("method").IsNullable(true).StringLength(200).Position(4);
            a.Property(p => p.RequestMethod).Name("request_method").IsNullable(true).StringLength(10).Position(5);
            a.Property(p => p.OperatorType).Name("operator_type").IsNullable(false).Position(6);
            a.Property(p => p.OperName).Name("oper_name").IsNullable(true).StringLength(50).Position(7);
            a.Property(p => p.UserId).Name("user_id").IsNullable(true).Position(8);
            a.Property(p => p.DeptId).Name("dept_id").IsNullable(true).Position(9);
            a.Property(p => p.DeptName).Name("dept_name").IsNullable(true).StringLength(50).Position(10);
            a.Property(p => p.ClientKey).Name("client_key").IsNullable(true).StringLength(64).Position(11);
            a.Property(p => p.DeviceType).Name("device_type").IsNullable(true).StringLength(32).Position(12);
            a.Property(p => p.Browser).Name("browser").IsNullable(true).StringLength(50).Position(13);
            a.Property(p => p.Os).Name("os").IsNullable(true).StringLength(50).Position(14);
            a.Property(p => p.OperUrl).Name("oper_url").IsNullable(true).StringLength(255).Position(15);
            a.Property(p => p.OperIp).Name("oper_ip").IsNullable(true).StringLength(128).Position(16);
            a.Property(p => p.OperLocation).Name("oper_location").IsNullable(true).StringLength(255).Position(17);
            a.Property(p => p.OperParam).Name("oper_param").IsNullable(true).StringLength(2000).Position(18);
            a.Property(p => p.JsonResult).Name("json_result").IsNullable(true).StringLength(2000).Position(19);
            a.Property(p => p.Status).Name("status").IsNullable(false).Position(20);
            a.Property(p => p.ErrorMsg).Name("error_msg").IsNullable(true).StringLength(2000).Position(21);
            a.Property(p => p.OperTime).Name("oper_time").IsNullable(true).Position(22);
            a.Property(p => p.CostTime).Name("cost_time").IsNullable(false).Position(23);
            a.Property(p => p.Action).Name("oper_action").IsNullable(true).StringLength(50).Position(24);
            a.Property(p => p.TargetType).Name("target_type").IsNullable(true).StringLength(50).Position(25);
            a.Property(p => p.TargetId).Name("target_id").IsNullable(true).StringLength(128).Position(26);
            a.Property(p => p.TraceId).Name("trace_id").IsNullable(true).StringLength(32).Position(27);

            a.Index("idx_sys_oper_log_oper_time", "oper_time");
            a.Index("idx_sys_oper_log_type_time", "business_type,oper_time");
            a.Index("idx_sys_oper_log_status_time", "status,oper_time");
            a.Index("idx_sys_oper_log_name_time", "oper_name,oper_time");
            a.Index("idx_sys_oper_log_client_time", "client_key,oper_time");
            a.Index("idx_sys_oper_log_trace", "trace_id");
        });

        // ── 登录日志（无审计基类）───────────────────────────
        Map<SysLoginInfo>(fsql, "sys_login_info", [], a =>
        {
            a.Property(p => p.InfoId).Name("info_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.UserName).Name("user_name").IsNullable(true).StringLength(50).Position(2);
            a.Property(p => p.ClientKey).Name("client_key").IsNullable(true).StringLength(64).Position(3);
            a.Property(p => p.DeviceType).Name("device_type").IsNullable(true).StringLength(32).Position(4);
            a.Property(p => p.Ipaddr).Name("ipaddr").IsNullable(true).StringLength(128).Position(5);
            a.Property(p => p.LoginLocation).Name("login_location").IsNullable(true).StringLength(255).Position(6);
            a.Property(p => p.Browser).Name("browser").IsNullable(true).StringLength(50).Position(7);
            a.Property(p => p.Os).Name("os").IsNullable(true).StringLength(50).Position(8);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.Msg).Name("msg").IsNullable(true).StringLength(255).Position(10);
            a.Property(p => p.LoginTime).Name("login_time").IsNullable(true).Position(11);

            a.Index("idx_sys_login_info_login_time", "login_time");
        });

        // ── 调度执行日志（无审计基类）─────────────────────────
        Map<SysJobLog>(fsql, "sys_job_log", [], a =>
        {
            a.Property(p => p.JobLogId).Name("job_log_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.JobName).Name("job_name").IsNullable(true).StringLength(64).Position(2);
            a.Property(p => p.JobGroup).Name("job_group").IsNullable(true).StringLength(64).Position(3);
            a.Property(p => p.ExecutorName).Name("executor_name").IsNullable(true).StringLength(128).Position(4);
            a.Property(p => p.JobParams).Name("job_params").IsNullable(true).StringLength(2000).Position(5);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(6);
            // 可空：已存在的开发库加列时不会因存量行缺值阻塞（统计/筛选按 COALESCE 视为 execution）
            a.Property(p => p.LogType).Name("log_type").IsNullable(true).StringLength(20).Position(12);
            a.Property(p => p.JobMessage).Name("job_message").IsNullable(true).StringLength(500).Position(7);
            a.Property(p => p.ExceptionInfo).Name("exception_info").IsNullable(true).StringLength(2000).Position(8);
            a.Property(p => p.StartTime).Name("start_time").IsNullable(true).Position(9);
            a.Property(p => p.StopTime).Name("stop_time").IsNullable(true).Position(10);
            a.Property(p => p.CostTime).Name("cost_time").IsNullable(false).Position(11);
            // misfire 结构化增强：原因码 / 进程内累计次数 / 最近时间，执行日志行留空
            a.Property(p => p.MisfireReasonCode).Name("misfire_reason_code").IsNullable(true).StringLength(32).Position(13);
            a.Property(p => p.MisfireCount).Name("misfire_count").IsNullable(true).Position(14);
            a.Property(p => p.LastMisfireTime).Name("last_misfire_time").IsNullable(true).Position(15);

            a.Index("idx_sys_job_log_job_name", "job_name");
            a.Index("idx_sys_job_log_start_time", "start_time");
            // 调度中心执行历史的两个筛选维度（分组/执行器 + 时间）
            a.Index("idx_sys_job_log_group_time", "job_group,start_time");
            a.Index("idx_sys_job_log_executor_time", "executor_name,start_time");
            // 概览统计与日志类型筛选（时间窗口内只看真实执行）
            a.Index("idx_sys_job_log_type_time", "log_type,start_time");
        });

        // ── 自定义定时任务定义（docs/需求说明-01-系统基础设施.md）──
        Map<SysJob>(fsql, "sys_job", ["DomainEvents"], a =>
        {
            a.Property(p => p.JobId).Name("job_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.JobKey).Name("job_key").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.JobName).Name("job_name").IsNullable(false).StringLength(64).Position(3);
            a.Property(p => p.ExecutorName).Name("executor_name").IsNullable(false).StringLength(128).Position(4);
            a.Property(p => p.JobGroup).Name("job_group").IsNullable(false).StringLength(64).Position(5);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(200).Position(6);
            a.Property(p => p.TriggerType).Name("trigger_type").IsNullable(false).StringLength(16).Position(7);
            a.Property(p => p.CronExpression).Name("cron_expression").IsNullable(true).StringLength(100).Position(8);
            a.Property(p => p.IntervalSeconds).Name("interval_seconds").IsNullable(true).Position(9);
            a.Property(p => p.JobParams).Name("job_params").IsNullable(true).StringLength(2000).Position(10);
            a.Property(p => p.MaxRetryTimes).Name("max_retry_times").IsNullable(true).Position(11);
            a.Property(p => p.RetryInterval).Name("retry_interval").IsNullable(true).Position(12);
            a.Property(p => p.Paused).Name("paused").IsNullable(false).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(16);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(17);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(18);

            // 稳定标识与展示名全局唯一：JobKey 是 Quartz 身份，JobName 是列表/日志展示与重名校验依据
            a.Index("uk_sys_job_job_key", "job_key", true);
            a.Index("uk_sys_job_job_name", "job_name", true);
            a.Index("idx_sys_job_executor", "executor_name");
        });

        // ── 模块种子注册表（模块裁剪治理与版本报告）───────────
        Map<SysModuleSeed>(fsql, "sys_module_seed", [], a =>
        {
            a.Property(p => p.ModuleName).Name("module_name").IsPrimary(true).IsIdentity(false).IsNullable(false).StringLength(64).Position(1);
            a.Property(p => p.SeedVersion).Name("seed_version").IsNullable(false).StringLength(32).Position(2);
            a.Property(p => p.AppliedAt).Name("applied_at").IsNullable(false).Position(3);
            a.Property(p => p.Detail).Name("detail").IsNullable(true).StringLength(-1).Position(4);
            a.Property(p => p.Disabled).Name("disabled").IsNullable(false).Position(5);
        });

    }
}
