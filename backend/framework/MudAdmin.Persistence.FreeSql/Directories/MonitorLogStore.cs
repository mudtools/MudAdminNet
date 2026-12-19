using FreeSql;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 系统日志落库端口实现：沿用原 Platform 消费者的字段映射与列宽截断规则，
/// 把 sys_oper_log / sys_login_info / sys_job_log 的 schema 细节收敛到持久化侧。
/// </summary>
public sealed class MonitorLogStore(IFreeSql fsql) : IMonitorLogStore
{
    public async Task WriteOperLogAsync(OperLogEvent entry, string? operLocation,
        CancellationToken ct = default)
    {
        await fsql.Insert(new SysOperLog
        {
            Title = LogFieldTruncator.Truncate(entry.Title, 50),
            BusinessType = entry.BusinessType,
            Method = LogFieldTruncator.Truncate(entry.Method, 200),
            RequestMethod = LogFieldTruncator.Truncate(entry.RequestMethod, 10),
            OperatorType = entry.OperatorType,
            OperName = LogFieldTruncator.Truncate(entry.OperName, 50),
            UserId = entry.UserId,
            DeptId = entry.DeptId,
            DeptName = LogFieldTruncator.Truncate(entry.DeptName, 50),
            ClientKey = LogFieldTruncator.Truncate(entry.ClientKey, 64),
            DeviceType = LogFieldTruncator.Truncate(entry.DeviceType, 32),
            Browser = LogFieldTruncator.Truncate(entry.Browser, 50),
            Os = LogFieldTruncator.Truncate(entry.Os, 50),
            OperUrl = LogFieldTruncator.Truncate(entry.OperUrl, 255),
            OperIp = LogFieldTruncator.Truncate(entry.OperIp, 128),
            OperLocation = LogFieldTruncator.Truncate(operLocation, 255),
            OperParam = LogFieldTruncator.Truncate(entry.OperParam, 2000),
            JsonResult = LogFieldTruncator.Truncate(entry.JsonResult, 2000),
            Status = entry.Status,
            ErrorMsg = LogFieldTruncator.Truncate(entry.ErrorMsg, 2000),
            OperTime = entry.OperTime,
            CostTime = entry.CostTime,
            Action = LogFieldTruncator.Truncate(entry.Action, 50),
            TargetType = LogFieldTruncator.Truncate(entry.TargetType, 50),
            TargetId = LogFieldTruncator.Truncate(entry.TargetId, 128),
            TraceId = LogFieldTruncator.Truncate(entry.TraceId, 32)
        }).ExecuteAffrowsAsync(ct);
    }

    public async Task WriteLoginInfoAsync(LoginInfoEvent entry, string? loginLocation,
        CancellationToken ct = default)
    {
        await fsql.Insert(new SysLoginInfo
        {
            UserName = LogFieldTruncator.Truncate(entry.UserName, 50),
            ClientKey = LogFieldTruncator.Truncate(entry.ClientKey, 64),
            DeviceType = LogFieldTruncator.Truncate(entry.DeviceType, 32),
            Ipaddr = LogFieldTruncator.Truncate(entry.Ipaddr, 128),
            LoginLocation = LogFieldTruncator.Truncate(loginLocation, 255),
            Browser = LogFieldTruncator.Truncate(entry.Browser, 50),
            Os = LogFieldTruncator.Truncate(entry.Os, 50),
            Status = LogFieldTruncator.Truncate(entry.Status, 1),
            Msg = LogFieldTruncator.Truncate(entry.Msg, 255),
            LoginTime = entry.LoginTime
        }).ExecuteAffrowsAsync(ct);
    }

    public async Task WriteJobLogAsync(JobLogEntry entry, CancellationToken ct = default)
    {
        await fsql.Insert(new SysJobLog
        {
            JobName = LogFieldTruncator.Truncate(entry.JobName, 64),
            JobGroup = LogFieldTruncator.Truncate(entry.JobGroup, 64),
            ExecutorName = LogFieldTruncator.Truncate(entry.ExecutorName, 128),
            JobParams = LogFieldTruncator.Truncate(entry.JobParams, 2000),
            Status = entry.Status,
            LogType = entry.LogType,
            JobMessage = LogFieldTruncator.Truncate(entry.Message, 500),
            ExceptionInfo = LogFieldTruncator.Truncate(entry.ExceptionInfo, 2000),
            StartTime = entry.StartTimeUtc,
            StopTime = entry.StopTimeUtc,
            CostTime = entry.CostTimeMs,
            // misfire 留痕列：仅 misfire 行承载，执行终态行为保持原样
            MisfireReasonCode = entry.MisfireReasonCode,
            MisfireCount = entry.MisfireCount,
            LastMisfireTime = entry.LastMisfireTime
        }).ExecuteAffrowsAsync(ct);
    }
}
