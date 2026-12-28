using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/JobLogQueryHandler.cs。

/// <summary>
/// 调度执行日志分页（GET /monitor/jobLog/list）：
/// jobName 模糊、jobGroup/executorName 等值、status 等值、开始时间区间（半开）；默认 job_log_id 降序。
/// </summary>
public sealed record GetSysJobLogPageQuery(
    PageQuery Page,
    string? JobName,
    string? JobGroup,
    string? ExecutorName,
    string? Status,
    string? LogType,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<PageResult<SysJobLogVo>>;

/// <summary>
/// 调度执行日志导出（POST /monitor/jobLog/export）：筛选口径与列表一致，不分页。
/// </summary>
public sealed record GetSysJobLogExportQuery(
    string? JobName,
    string? JobGroup,
    string? ExecutorName,
    string? Status,
    string? LogType,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<IReadOnlyList<SysJobLogExportVo>>;

/// <summary>单条调度执行日志详情（AI 工具 异常全文续读 含自定义任务展示名）</summary>
public sealed record GetSysJobLogDetailQuery(long JobLogId) : IQuery<SysJobLogVo?>;
