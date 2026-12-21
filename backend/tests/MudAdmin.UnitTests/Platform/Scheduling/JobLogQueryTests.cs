using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using Quartz;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.Monitor;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using RetentionOptions = MudAdmin.SharedKernel.Options.RetentionOptions;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 调度日志查询/清理测试（docs/需求说明-01-系统基础设施.md J1，Sqlite 临时库）：
/// 分页与默认主键降序、jobName 模糊/status 等值/时间半开区间过滤、排序白名单、
/// 批量删除与清空、JobLogCleanJob 保留期清理。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class JobLogQueryTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_joblog_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly GetSysJobLogPageQueryHandler _handler;
    private readonly SysLogRepository _repository;

    public JobLogQueryTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysJobLog>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);

        var uowm = new UnitOfWorkManager(_fsql);
        _handler = new GetSysJobLogPageQueryHandler(new ReadOnlyDatabase(uowm.Orm, _fsql, uowm));
        _repository = new SysLogRepository(_fsql);

        var baseTime = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        _fsql.Insert(new List<SysJobLog>
        {
            new() { JobLogId = 1, JobName = "alipayBillTask", JobGroup = "mudadmin", ExecutorName = "alipayBillTask", Status = "0", StartTime = baseTime, CostTime = 30 },
            new() { JobLogId = 2, JobName = "wechatBillTask", JobGroup = "mudadmin", ExecutorName = "wechatBillTask", Status = "1", StartTime = baseTime.AddHours(1), CostTime = 10 },
            new() { JobLogId = 3, JobName = "summaryBillTask", JobGroup = "mudadmin", ExecutorName = "summaryBillTask", Status = "0", StartTime = baseTime.AddHours(2), CostTime = 20 },
            new() { JobLogId = 4, JobName = "testBroadcastJob", JobGroup = "mudadmin", ExecutorName = "testBroadcastJob", Status = "0", StartTime = baseTime.AddHours(3), CostTime = 50 },
            new() { JobLogId = 5, JobName = "testStaticShardingJob", JobGroup = "mudadmin", ExecutorName = "testStaticShardingJob", Status = "1", StartTime = baseTime.AddHours(4), CostTime = 40 },
            new() { JobLogId = 6, JobName = "jobLogClean", JobGroup = "mudadmin", ExecutorName = "jobLogClean", Status = "0", StartTime = baseTime.AddHours(5), CostTime = 5 },
            new() { JobLogId = 7, JobName = "workflowEventTimer", JobGroup = "mudadmin", ExecutorName = "workflowEventTimer", Status = "0", StartTime = baseTime.AddHours(6), CostTime = 60 }
        }).ExecuteAffrows();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    private ValueTask<PageResult<SysJobLogVo>> Query(
        int? pageNum = 1, int? pageSize = 10, string? jobName = null, string? status = null,
        DateTime? begin = null, DateTime? end = null, string? orderBy = null, string? isAsc = null,
        string? jobGroup = null, string? executorName = null)
        => _handler.Handle(new GetSysJobLogPageQuery(
            new PageQuery { PageNum = pageNum, PageSize = pageSize, OrderByColumn = orderBy, IsAsc = isAsc },
            jobName, jobGroup, executorName, status, null, begin, end, null), CancellationToken.None);

    [Fact]
    public async Task 日志类型应可过滤且执行日志默认标记为execution()
    {
        var misfireTime = new DateTime(2026, 1, 10, 9, 0, 0, DateTimeKind.Utc);
        _fsql.Insert(new SysJobLog
        {
            JobLogId = 99,
            JobName = "alipayBillTask",
            JobGroup = "mudadmin",
            Status = "1",
            LogType = JobLogTypes.Misfire,
            JobMessage = "misfire 补偿",
            StartTime = misfireTime,
            StopTime = misfireTime,
            CostTime = 0,
            MisfireReasonCode = JobMisfireReasons.SchedulerNotRunning,
            MisfireCount = 3,
            LastMisfireTime = misfireTime
        }).ExecuteAffrows();

        var misfires = await _handler.Handle(
            new GetSysJobLogPageQuery(new PageQuery { PageNum = 1, PageSize = 10 },
                null, null, null, null, JobLogTypes.Misfire, null, null, null),
            CancellationToken.None);
        var misfireRow = Assert.Single(misfires.Rows);
        Assert.Equal(99, misfireRow.JobLogId);
        Assert.Equal(JobLogTypes.Misfire, misfireRow.LogType);
        // 结构化原因直接来自列，不依赖消息文本；执行日志行这三个字段留空
        Assert.Equal(JobMisfireReasons.SchedulerNotRunning, misfireRow.MisfireReasonCode);
        Assert.Equal(3, misfireRow.MisfireCount);
        Assert.Equal(DateTimeKind.Utc, misfireRow.LastMisfireTime!.Value.Kind);
        Assert.Equal(misfireTime, misfireRow.LastMisfireTime);

        var executions = await _handler.Handle(
            new GetSysJobLogPageQuery(new PageQuery { PageNum = 1, PageSize = 10 },
                null, null, null, null, JobLogTypes.Execution, null, null, null),
            CancellationToken.None);
        Assert.Equal(7, executions.Total);
        Assert.All(executions.Rows, row => Assert.Equal(JobLogTypes.Execution, row.LogType));
    }

    [Fact]
    public async Task 分页应默认按主键降序()
    {
        var page = await Query(pageNum: 1, pageSize: 3);

        Assert.Equal(7, page.Total);
        Assert.Equal(3, page.Rows.Count);
        Assert.Equal(new long[] { 7, 6, 5 }, page.Rows.Select(r => r.JobLogId));

        var page2 = await Query(pageNum: 2, pageSize: 3);
        Assert.Equal(new long[] { 4, 3, 2 }, page2.Rows.Select(r => r.JobLogId));
    }

    [Fact]
    public async Task 任务名应模糊过滤()
    {
        var page = await Query(jobName: "Bill");

        Assert.Equal(3, page.Total);
        Assert.All(page.Rows, r => Assert.Contains("Bill", r.JobName));
    }

    [Fact]
    public async Task 状态应等值过滤()
    {
        var page = await Query(status: "1");

        Assert.Equal(2, page.Total);
        Assert.All(page.Rows, r => Assert.Equal("1", r.Status));
    }

    [Fact]
    public async Task 分组与执行器应等值过滤()
    {
        await _fsql.Update<SysJobLog>().Set(a => a.JobGroup, "workflow")
            .Where(a => a.JobLogId == 7).ExecuteAffrowsAsync();
        await _fsql.Update<SysJobLog>().Set(a => a.ExecutorName, "exec-alias")
            .Where(a => a.JobLogId == 6).ExecuteAffrowsAsync();

        var byGroup = await Query(jobGroup: "workflow");
        Assert.Equal(7, Assert.Single(byGroup.Rows).JobLogId);

        var byExecutor = await Query(executorName: "exec-alias");
        Assert.Equal(6, Assert.Single(byExecutor.Rows).JobLogId);
    }

    [Fact]
    public async Task 时间区间应为半开()
    {
        var begin = new DateTime(2026, 1, 10, 1, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 1, 10, 3, 0, 0, DateTimeKind.Utc);

        var page = await Query(begin: begin, end: end);

        // [01:00, 03:00)：含 01:00/02:00，不含 03:00
        Assert.Equal(2, page.Total);
        Assert.Equal(new long[] { 3, 2 }, page.Rows.Select(r => r.JobLogId));
    }

    [Fact]
    public async Task 时间字段应带Utc标记()
    {
        // 读模型按构造参数投影，AOP 无法标记 Kind；漏标会以无 Z 的浮空时间下发，前端不换算时区
        var page = await Query(pageNum: 1, pageSize: 1);

        var row = Assert.Single(page.Rows);
        Assert.Equal(DateTimeKind.Utc, row.StartTime!.Value.Kind);
        Assert.Equal(new DateTime(2026, 1, 10, 6, 0, 0), row.StartTime!.Value);
    }

    [Fact]
    public async Task 白名单排序应生效()
    {
        var page = await Query(orderBy: "costTime", isAsc: "asc");

        Assert.Equal(new long[] { 6, 2, 3, 1, 5, 4, 7 }, page.Rows.Select(r => r.JobLogId));
    }

    [Fact]
    public async Task 非白名单排序应拒绝()
    {
        await Assert.ThrowsAsync<ServiceException>(async () => await Query(orderBy: "notAColumn", isAsc: "asc"));
    }

    [Fact]
    public async Task 批量删除应只删指定行()
    {
        var handler = new DeleteSysJobLogCommandHandler(_repository);

        await handler.Handle(new DeleteSysJobLogCommand([1L, 3L]), CancellationToken.None);

        var page = await Query();
        Assert.Equal(5, page.Total);
        Assert.DoesNotContain(page.Rows, r => r.JobLogId is 1 or 3);
    }

    [Fact]
    public async Task 空Id批量删除应为无操作()
    {
        var handler = new DeleteSysJobLogCommandHandler(_repository);

        await handler.Handle(new DeleteSysJobLogCommand([]), CancellationToken.None);

        Assert.Equal(7, (await Query()).Total);
    }

    [Fact]
    public async Task 清空应删除全部日志()
    {
        var handler = new CleanSysJobLogCommandHandler(_repository);

        await handler.Handle(new CleanSysJobLogCommand(), CancellationToken.None);

        Assert.Equal(0, (await Query()).Total);
    }

    [Fact]
    public async Task 清理任务应只删超期日志()
    {
        // 相对当前时间造数：两条超期（40 天前），其余刷新为当前时间，避免测试随日历过期
        await _fsql.Update<SysJobLog>()
            .Set(a => a.StartTime, DateTime.UtcNow.AddDays(-40))
            .Where(a => a.JobLogId <= 2).ExecuteAffrowsAsync();
        await _fsql.Update<SysJobLog>()
            .Set(a => a.StartTime, DateTime.UtcNow)
            .Where(a => a.JobLogId > 2).ExecuteAffrowsAsync();

        var job = new JobLogCleanJob(NullLogger<JobLogCleanJob>.Instance,
            new ExponentialBackoffJobRetryPolicy(), new SysJobLogWriter(new MonitorLogStore(_fsql), NullLogger<SysJobLogWriter>.Instance),
            new MonitorCleanupStore(_fsql),
            Options.Create(new RetentionOptions { JobLogDays = 30 }),
            TimeProvider.System);
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<JobLogCleanJob>().WithIdentity("jobLogClean", "mudadmin").Build());
        context.MergedJobDataMap.Returns([]);

        await job.Execute(context);

        // 清理任务自身也会落一条执行日志（雪花主键），仅核对种子行（JobLogId 1~7）
        var seed = (await Query()).Rows.Where(r => r.JobLogId <= 7).ToList();
        Assert.Equal(5, seed.Count);
        Assert.DoesNotContain(seed, r => r.JobLogId <= 2);
    }

    [Fact]
    public async Task 清理任务保留期非正应跳过()
    {
        var job = new JobLogCleanJob(NullLogger<JobLogCleanJob>.Instance,
            new ExponentialBackoffJobRetryPolicy(), new SysJobLogWriter(new MonitorLogStore(_fsql), NullLogger<SysJobLogWriter>.Instance),
            new MonitorCleanupStore(_fsql),
            Options.Create(new RetentionOptions { JobLogDays = 0 }),
            TimeProvider.System);
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<JobLogCleanJob>().WithIdentity("jobLogClean", "mudadmin").Build());
        context.MergedJobDataMap.Returns([]);

        await job.Execute(context);

        // 保留期非正不清理；种子行（JobLogId 1~7）应全部保留（清理任务自身另落一条日志）
        Assert.Equal(7, (await Query()).Rows.Count(r => r.JobLogId <= 7));
    }
}