using System.Data;
using System.Globalization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 调度概览读模型（docs/需求说明-01-系统基础设施.md）：
/// 指标与失败 Top5 走 sys_job_log 聚合（只读库，可接受复制延迟），
/// "即将触发"来自调度器 Trigger 的 NextFireTimeUtc，"在线实例"来自实例注册表；
/// "执行端运行态"按实例注册表 role=worker 心跳与 InstanceRegistry 模式判定（docs/需求说明-06-AI知识库.md §F1）。
/// 聚合用最小可移植 SQL（不依赖 LIMIT/窗口函数），结果按列序号读取，避免各方言列名大小写差异。
/// </summary>
public sealed class GetJobOverviewQueryHandler(
    ReadOnlyDatabase db,
    IJobScheduler scheduler,
    IInstanceRegistry instanceRegistry,
    IOptions<SchedulingOptions> schedulingOptions,
    TimeProvider timeProvider) : IQueryHandler<GetJobOverviewQuery, JobOverviewVo>
{
    private static readonly int[] AllowedWindows = [1, 24, 168];

    /// <summary>执行端角色（与 SchedulingInstanceHeartbeat 上报的 role 一致）</summary>
    private const string WorkerRole = "worker";

    public async ValueTask<JobOverviewVo> Handle(GetJobOverviewQuery query, CancellationToken cancellationToken)
    {
        var hours = AllowedWindows.Contains(query.Hours) ? query.Hours : 24;
        var since = timeProvider.GetUtcNow().AddHours(-hours).UtcDateTime;

        var (executions, success, failed, averageCostMs) = await ReadStatisticsAsync(since, cancellationToken);
        var failureTop = await ReadFailureTopAsync(since, cancellationToken);
        var upcoming = await ReadUpcomingAsync(scheduler, cancellationToken);
        var instances = await instanceRegistry.GetInstancesAsync(cancellationToken);
        var onlineInstances = instances.Count(item => item.Online);
        var workerOnlineCount = instances.Count(item => item.Online && IsWorker(item));

        var successRate = executions == 0 ? 0 : Math.Round(success * 100d / executions, 1);

        var options = schedulingOptions.Value;
        return new JobOverviewVo(hours, executions, success, failed, successRate, averageCostMs,
            onlineInstances, ResolveWorkerStatus(options.InstanceRegistry, instances), workerOnlineCount,
            options.InstanceRegistry, options.UseAdoStore, failureTop, upcoming);
    }

    /// <summary>
    /// 执行端运行态判定：单机注册表（Single）拿不到跨进程事实，
    /// 恒为 undetectable（不误报"执行端离线"）；Redis 注册表按 role=worker 记录的有无与在线标记分三态。
    /// </summary>
    private static string ResolveWorkerStatus(string instanceRegistry, IReadOnlyList<InstanceHeartbeatInfo> instances)
    {
        if (!string.Equals(instanceRegistry, "Redis", StringComparison.OrdinalIgnoreCase))
        {
            return JobWorkerStatus.Undetectable;
        }

        var workerInstances = instances.Where(IsWorker).ToList();
        return workerInstances.Count == 0
            ? JobWorkerStatus.NoRecord
            : workerInstances.Any(item => item.Online) ? JobWorkerStatus.Online : JobWorkerStatus.Offline;
    }

    private static bool IsWorker(InstanceHeartbeatInfo instance)
        => string.Equals(instance.Role, WorkerRole, StringComparison.OrdinalIgnoreCase);

    /// <summary>窗口内执行次数/成功/失败/平均耗时（成功任务的平均耗时，单位毫秒）</summary>
    private async Task<(int Executions, int Success, int Failed, long AverageCostMs)> ReadStatisticsAsync(
        DateTime since, CancellationToken cancellationToken)
    {
        const string sql = """
                           SELECT COUNT(*),
                                  SUM(CASE WHEN status = '0' THEN 1 ELSE 0 END),
                                  SUM(CASE WHEN status = '1' THEN 1 ELSE 0 END),
                                  SUM(CASE WHEN status = '0' THEN cost_time ELSE 0 END)
                           FROM sys_job_log
                           WHERE start_time >= @since
                             AND COALESCE(log_type, 'execution') = 'execution'
                           """;

        var table = await QueryLogAsync(sql, since, cancellationToken);
        if (table.Rows.Count == 0)
        {
            return (0, 0, 0, 0);
        }

        var row = table.Rows[0];
        var executions = ToInt(row[0]);
        var success = ToInt(row[1]);
        var failed = ToInt(row[2]);
        var successCostSum = ToLong(row[3]);
        var average = success > 0 ? successCostSum / success : 0;
        return (executions, success, failed, average);
    }

    /// <summary>失败 Top5（按任务+分组聚合；排序在 SQL，取前 5 在内存，避免方言 LIMIT 差异）</summary>
    private async Task<IReadOnlyList<JobFailureTopVo>> ReadFailureTopAsync(DateTime since, CancellationToken cancellationToken)
    {
        const string sql = """
                           SELECT l.job_name, l.job_group, COUNT(*), MAX(l.start_time),
                                  COALESCE(MAX(j.job_name), l.job_name)
                           FROM sys_job_log l
                           LEFT JOIN sys_job j ON j.job_key = l.job_name AND l.job_group = 'custom'
                           WHERE l.status = '1' AND l.start_time >= @since
                             AND COALESCE(l.log_type, 'execution') = 'execution'
                           GROUP BY l.job_name, l.job_group
                           ORDER BY COUNT(*) DESC
                           """;

        var table = await QueryLogAsync(sql, since, cancellationToken);
        var items = new List<JobFailureTopVo>(Math.Min(5, table.Rows.Count));
        foreach (DataRow row in table.Rows)
        {
            if (items.Count >= 5)
            {
                break;
            }

            items.Add(new JobFailureTopVo(
                row[0] as string ?? string.Empty,
                row[1] as string ?? string.Empty,
                ToInt(row[2]),
                row[3] is DateTime last ? new DateTimeOffset(DateTime.SpecifyKind(last, DateTimeKind.Utc)) : null,
                row[4] as string ?? row[0] as string));
        }

        return items;
    }

    /// <summary>即将触发 Top5（有触发器、未暂停、有下次触发时间）</summary>
    private static async Task<IReadOnlyList<JobUpcomingVo>> ReadUpcomingAsync(IJobScheduler scheduler, CancellationToken cancellationToken)
    {
        var jobs = await scheduler.GetJobsAsync(cancellationToken);
        return jobs
            .Where(job => job.Scheduled && !job.Paused && job.NextFireTimeUtc.HasValue)
            .OrderBy(job => job.NextFireTimeUtc)
            .Take(5)
            .Select(job => new JobUpcomingVo(job.Name, job.Group, job.NextFireTimeUtc!.Value, job.Cron,
                job.IntervalSeconds, job.DisplayName ?? job.Name))
            .ToList();
    }

    /// <summary>
    /// 执行带 <c>@since</c> 的 sys_job_log 聚合 SQL。
    /// 全局 FreeSql 配置启用了 <c>UseNoneCommandParameter(true)</c>，MySQL Provider 不会为原始 Ado.Sql 的
    /// 匿名对象参数登记 DbParameter（执行时报 "Parameter '@since' must be defined"），
    /// 因此统一走 <c>CommandFluent</c> 显式登记参数。
    /// </summary>
    private Task<DataTable> QueryLogAsync(string sql, DateTime since, CancellationToken cancellationToken)
        => db.Orm.Ado.CommandFluent(sql).WithParameter("since", since).ExecuteDataTableAsync(cancellationToken);

    private static int ToInt(object? value)
        => value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);

    private static long ToLong(object? value)
        => value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
}

/// <summary>调度实例列表读模型（Redis 注册表 / 单机实现统一投影）</summary>
public sealed class GetJobInstanceQueryHandler(
    IInstanceRegistry instanceRegistry,
    IOptions<SchedulingOptions> options) : IQueryHandler<GetJobInstanceQuery, IReadOnlyList<JobInstanceVo>>
{
    public async ValueTask<IReadOnlyList<JobInstanceVo>> Handle(GetJobInstanceQuery query, CancellationToken cancellationToken)
    {
        var current = options.Value.InstanceId;
        var instances = await instanceRegistry.GetInstancesAsync(cancellationToken);
        return instances
            .Select(item => new JobInstanceVo(item.InstanceId, item.Role, item.LastHeartbeatAt, item.Online,
                string.Equals(item.InstanceId, current, StringComparison.Ordinal)))
            .ToList();
    }
}
