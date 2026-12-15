using System.Data;
using System.Globalization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 单任务失败诊断读模型（AI 工具 A4）：窗口内的执行统计、失败时间线、异常聚类与 misfire 计数。
/// 聚合走最小可移植 SQL（条件聚合替代窗口函数/LIMIT），失败样本走 FreeSql 取最近 100 条后在内存归一化，
/// 避免各方言列名大小写差异，也避免把整表异常文本拉进内存。
/// </summary>
public sealed class GetJobDiagnosisQueryHandler(
    ReadOnlyDatabase db,
    TimeProvider timeProvider) : IQueryHandler<GetJobDiagnosisQuery, JobDiagnosisVo>
{
    /// <summary>参与聚类的最大失败样本数</summary>
    private const int MaxFailureSamples = 100;

    /// <summary>返回给模型的时间线条目数</summary>
    private const int TimelineItems = 8;

    public async ValueTask<JobDiagnosisVo> Handle(GetJobDiagnosisQuery query, CancellationToken cancellationToken)
    {
        var hours = Math.Clamp(query.Hours <= 0 ? 24 : query.Hours, 1, 720);
        var since = timeProvider.GetUtcNow().AddHours(-hours).UtcDateTime;
        var name = query.JobName ?? string.Empty;

        var (executions, success, failed) = await ReadStatisticsAsync(name, query.Group, since, cancellationToken);
        var (firstFailureAt, lastFailureAt, lastSuccessAt) =
            await ReadTimeBoundsAsync(name, query.Group, since, cancellationToken);
        var (misfireCount, misfireLastAt) = await ReadMisfireAsync(name, query.Group, since, cancellationToken);
        var failures = await ReadFailureSamplesAsync(name, query.Group, since, cancellationToken);

        var clusters = Cluster(failures).ToList();
        var timeline = failures.OrderBy(item => item.OccurredAt).TakeLast(TimelineItems).ToList();
        var hints = ResolveHints(executions, success, failed, clusters, misfireCount);

        return new JobDiagnosisVo(
            name,
            query.Group,
            hours,
            executions,
            success,
            failed,
            executions == 0 ? 0 : Math.Round(failed * 100d / executions, 1),
            firstFailureAt,
            lastFailureAt,
            lastSuccessAt,
            [.. timeline],
            [.. clusters],
            misfireCount,
            misfireLastAt,
            hints);
    }

    /// <summary>窗口内执行/成功/失败计数</summary>
    private async Task<(int Executions, int Success, int Failed)> ReadStatisticsAsync(
        string jobName, string? group, DateTime since, CancellationToken cancellationToken)
    {
        var sql = """
                  SELECT COUNT(*),
                         COALESCE(SUM(CASE WHEN status = '0' THEN 1 ELSE 0 END), 0),
                         COALESCE(SUM(CASE WHEN status = '1' THEN 1 ELSE 0 END), 0)
                  FROM sys_job_log
                  WHERE start_time >= @since
                    AND COALESCE(log_type, 'execution') = 'execution'
                    AND job_name = @jobName
                    AND (@group IS NULL OR job_group = @group)
                  """;

        using var table = await QueryLogAsync(sql, jobName, group, since, cancellationToken);
        if (table.Rows.Count == 0)
        {
            return (0, 0, 0);
        }

        var row = table.Rows[0];
        return (ToInt(row[0]), ToInt(row[1]), ToInt(row[2]));
    }

    /// <summary>首次/最近失败时刻与最近成功时刻</summary>
    private async Task<(DateTimeOffset? FirstFailureAt, DateTimeOffset? LastFailureAt, DateTimeOffset? LastSuccessAt)>
        ReadTimeBoundsAsync(string jobName, string? group, DateTime since, CancellationToken cancellationToken)
    {
        var sql = """
                  SELECT MIN(CASE WHEN status = '1' THEN start_time END),
                         MAX(CASE WHEN status = '1' THEN start_time END),
                         MAX(CASE WHEN status = '0' THEN start_time END)
                  FROM sys_job_log
                  WHERE start_time >= @since
                    AND COALESCE(log_type, 'execution') = 'execution'
                    AND job_name = @jobName
                    AND (@group IS NULL OR job_group = @group)
                  """;

        using var table = await QueryLogAsync(sql, jobName, group, since, cancellationToken);
        if (table.Rows.Count == 0)
        {
            return (null, null, null);
        }

        var row = table.Rows[0];
        return (AsUtc(row[0]), AsUtc(row[1]), AsUtc(row[2]));
    }

    /// <summary>窗口内 misfire 次数与最近一次</summary>
    private async Task<(int Count, DateTimeOffset? LastAt)> ReadMisfireAsync(
        string jobName, string? group, DateTime since, CancellationToken cancellationToken)
    {
        var sql = """
                  SELECT COUNT(*), MAX(start_time)
                  FROM sys_job_log
                  WHERE start_time >= @since
                    AND log_type = 'misfire'
                    AND job_name = @jobName
                    AND (@group IS NULL OR job_group = @group)
                  """;

        using var table = await QueryLogAsync(sql, jobName, group, since, cancellationToken);
        if (table.Rows.Count == 0)
        {
            return (0, null);
        }

        var row = table.Rows[0];
        return (ToInt(row[0]), AsUtc(row[1]));
    }

    /// <summary>窗口内最近失败样本（按开始时间倒序取前 100 条；异常全文可能很长，只取必要列）</summary>
    private async Task<IReadOnlyList<JobFailureTimelineItemVo>> ReadFailureSamplesAsync(
        string jobName, string? group, DateTime since, CancellationToken cancellationToken)
    {
        var select = db.Orm.Select<SysJobLog>()
            .Where(log => log.Status == "1"
                          && (log.LogType == null || log.LogType == JobLogTypes.Execution)
                          && log.StartTime >= since
                          && log.JobName == jobName);
        if (!string.IsNullOrEmpty(group))
        {
            select = select.Where(log => log.JobGroup == group!);
        }

        // 先取原始列再在内存归一：自定义 AsUtc 无法翻译成 SQL 函数（各方言无此函数），
        // 投影里调用会把表达式树交给 FreeSql 解析并直接报错。
        var rows = await select
            .OrderByDescending(log => log.StartTime)
            .Take(MaxFailureSamples)
            .ToListAsync(log => new { log.StartTime, log.ExceptionInfo }, cancellationToken);
        return rows
            .Select(row => new JobFailureTimelineItemVo(
                AsUtc(row.StartTime), SummarizeException(row.ExceptionInfo)))
            .ToList();
    }

    /// <summary>异常聚类：按「异常类型 + 归一化首行」计数，数字/路径/引号内容先归一，避免同一类被拆散</summary>
    private static List<JobExceptionClusterVo> Cluster(IReadOnlyList<JobFailureTimelineItemVo> failures)
    {
        return failures
            .Where(item => !string.IsNullOrWhiteSpace(item.ExceptionSummary))
            .GroupBy(item => item.ExceptionSummary!, StringComparer.Ordinal)
            .Select(groupItem => new JobExceptionClusterVo(
                ExtractExceptionType(groupItem.Key),
                groupItem.Key,
                groupItem.Count(),
                groupItem.Max(item => item.OccurredAt)))
            .OrderByDescending(cluster => cluster.Count)
            .Take(5)
            .ToList();
    }

    /// <summary>异常摘要：截断到首行并去掉毫秒级细节，控制 token 成本</summary>
    private static string? SummarizeException(string? exceptionInfo)
    {
        if (string.IsNullOrWhiteSpace(exceptionInfo))
        {
            return null;
        }

        var firstLine = exceptionInfo.Split('\n', StringSplitOptions.TrimEntries)[0];
        return firstLine.Length <= 200 ? firstLine : firstLine[..200] + "…";
    }

    private static string ExtractExceptionType(string summary)
    {
        var index = summary.IndexOf(':');
        return index > 0 ? summary[..index].Trim() : summary;
    }

    /// <summary>命中规则（稳定编号，便于模型引用与前端展示；不含根因推断）</summary>
    private static List<string> ResolveHints(int executions, int success, int failed,
        IReadOnlyList<JobExceptionClusterVo> clusters, int misfireCount)
    {
        var hints = new List<string>(4);
        if (executions > 0 && failed == executions)
        {
            hints.Add("all_failed");
        }

        if (failed >= 5 && executions > 0 && failed * 100d / executions >= 30)
        {
            hints.Add("high_failure_rate");
        }

        if (clusters.Any(cluster => cluster.Count >= 3))
        {
            hints.Add("repeated_same_exception");
        }

        if (misfireCount > 0)
        {
            hints.Add("recent_misfire");
        }

        if (hints.Count == 0 && success > 0)
        {
            hints.Add("healthy");
        }

        return hints;
    }

    /// <summary>
    /// 执行带 <c>@since</c>/<c>@jobName</c>/<c>@group</c> 的 sys_job_log 聚合 SQL。
    /// 全局 FreeSql 启用 UseNoneCommandParameter(true)，匿名对象参数不会被登记，统一走 CommandFluent 显式登记。
    /// </summary>
    private Task<DataTable> QueryLogAsync(string sql, string jobName, string? group, DateTime since,
        CancellationToken cancellationToken)
        => db.Orm.Ado.CommandFluent(sql)
            .WithParameter("since", since)
            .WithParameter("jobName", jobName)
            .WithParameter("group", group ?? (object)DBNull.Value)
            .ExecuteDataTableAsync(cancellationToken);

    private static int ToInt(object? value)
        => value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);

    private static DateTimeOffset? AsUtc(object? value)
        => value is { } raw &&raw is not DBNull
            ? DateUtils.EnsureUtc(Convert.ToDateTime(raw, CultureInfo.InvariantCulture))
            : null;
}
