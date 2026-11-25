using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 调度日志落库实现：把执行器基类产出的终态载荷写入 sys_job_log，
/// 按列宽截断字符串；写入失败仅记录日志，不向上抛出。
/// </summary>
public sealed partial class SysJobLogWriter(IFreeSql fsql, ILogger<SysJobLogWriter> logger) : IJobLogWriter
{
    public async Task WriteAsync(JobLogEntry entry, CancellationToken ct = default)
    {
        try
        {
            await fsql.Insert(new SysJobLog
            {
                JobName = LogFieldTruncator.Truncate(entry.JobName, 64),
                JobGroup = LogFieldTruncator.Truncate(entry.JobGroup, 64),
                ExecutorName = LogFieldTruncator.Truncate(entry.ExecutorName, 128),
                JobParams = LogFieldTruncator.Truncate(entry.JobParams, 2000),
                Status = entry.Status,
                LogType = JobLogTypes.Execution,
                JobMessage = LogFieldTruncator.Truncate(entry.Message, 500),
                ExceptionInfo = LogFieldTruncator.Truncate(entry.ExceptionInfo, 2000),
                StartTime = entry.StartTimeUtc,
                StopTime = entry.StopTimeUtc,
                CostTime = entry.CostTimeMs
            }).ExecuteAffrowsAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log.LogWriteFailed(logger, ex, entry.ExecutorName, entry.JobName);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "调度日志落库失败（不影响任务结果）：{Executor}（job={Job}）")]
        public static partial void LogWriteFailed(ILogger logger, Exception exception, string executor, string job);
    }
}
