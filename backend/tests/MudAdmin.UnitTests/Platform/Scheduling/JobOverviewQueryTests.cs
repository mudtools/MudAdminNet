using FreeSql;

using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.Monitor;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 调度概览聚合测试（docs/需求说明-01-系统基础设施.md，Sqlite 临时库）：
/// 窗口内执行次数/成功率/平均耗时、失败 Top5 聚合、即将触发筛选（暂停/无触发器排除）、
/// 在线实例计数与执行端运行态四态矩阵（docs/需求说明-06-AI知识库.md §F1）。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class JobOverviewQueryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string[] ExpectedUpcomingJobNames = ["jobA", "jobB"];

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_joboverview_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public JobOverviewQueryTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysJobLog>();
        // 失败 Top5 现左连 sys_job 回填自定义任务展示名（无匹配时回落 JobName）
        _fsql.CodeFirst.SyncStructure<SysJob>();
        SnowflakeId.Initialize();

        _fsql.Insert(new List<SysJobLog>
        {
            // 窗口内：3 成功 + 2 失败；成功耗时 30/50/100 → 平均 60ms
            new() { JobLogId = 1, JobName = "jobA", JobGroup = "mudadmin", Status = "0", StartTime = Now.AddHours(-2), CostTime = 30 },
            new() { JobLogId = 2, JobName = "jobA", JobGroup = "mudadmin", Status = "0", StartTime = Now.AddHours(-1), CostTime = 50 },
            new() { JobLogId = 3, JobName = "jobB", JobGroup = "workflow", Status = "0", StartTime = Now.AddMinutes(-30), CostTime = 100 },
            new() { JobLogId = 4, JobName = "jobA", JobGroup = "mudadmin", Status = "1", StartTime = Now.AddMinutes(-20), CostTime = 10 },
            new() { JobLogId = 5, JobName = "jobB", JobGroup = "workflow", Status = "1", StartTime = Now.AddMinutes(-10), CostTime = 10 },
            // 窗口外（2 天前）：不应计入 24h 统计
            new() { JobLogId = 6, JobName = "jobOld", JobGroup = "mudadmin", Status = "1", StartTime = Now.AddDays(-2), CostTime = 10 },
            // misfire 留痕（status=1）不是一次执行：不得计入执行次数/失败 Top，否则概览长期虚高
            new() { JobLogId = 7, JobName = "jobA", JobGroup = "mudadmin", Status = "1", LogType = JobLogTypes.Misfire, StartTime = Now.AddMinutes(-5), CostTime = 0 }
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

    [Fact]
    public async Task 概览应按窗口聚合指标与失败Top5()
    {
        var handler = BuildHandler(new JobScheduleItem[]
        {
            new("jobA", "mudadmin", "jobA", null, "cron", "0 0/5 * * * ?", null, Now.AddMinutes(5), false),
            new("jobB", "workflow", "jobB", null, "interval", null, 30, Now.AddMinutes(10), false),
            new("pausedJob", "mudadmin", "pausedJob", null, "cron", "0 0 * * * ?", null, Now.AddMinutes(1), true),
            new("manualJob", "mudadmin", "manualJob", null, "manual", null, null, null, false)
        }, instances: [Worker("w-1", online: true), Api("api-manager")], scheduling: RedisScheduling(useAdoStore: true));

        var overview = await handler.Handle(new GetJobOverviewQuery(24), CancellationToken.None);

        Assert.Equal(24, overview.Hours);
        Assert.Equal(5, overview.Executions);
        Assert.Equal(3, overview.Success);
        Assert.Equal(2, overview.Failed);
        Assert.Equal(60d, overview.SuccessRate);
        Assert.Equal(60, overview.AverageCostMs);
        Assert.Equal(2, overview.OnlineInstances);
        Assert.Equal("Redis", overview.InstanceRegistry);
        Assert.True(overview.UseAdoStore);

        // 失败 Top：jobA/jobB 各 1 次（窗口外 jobOld 与窗口内 misfire 均不计入）
        Assert.Equal(2, overview.FailureTop.Count);
        Assert.All(overview.FailureTop, item => Assert.Equal(1, item.Failures));
        Assert.DoesNotContain(overview.FailureTop, item => item.JobName == "jobOld");

        // 即将触发：排除暂停与仅手动的任务，按时间升序
        Assert.Equal(ExpectedUpcomingJobNames, overview.Upcoming.Select(item => item.JobName));
    }

    [Fact]
    public async Task 非法窗口应回落到24小时()
    {
        var handler = BuildHandler([], instances: []);

        var overview = await handler.Handle(new GetJobOverviewQuery(999), CancellationToken.None);

        // 非法窗口回落 24h：仍应统计窗口内 5 条记录（而不是 0 或 999 小时）
        Assert.Equal(24, overview.Hours);
        Assert.Equal(5, overview.Executions);
        Assert.Empty(overview.Upcoming);
    }

    [Fact]
    public async Task 执行端运行态_Redis下worker在线应判online()
    {
        var handler = BuildHandler([], instances: [Worker("w-1", online: true), Api("api-manager")],
            scheduling: RedisScheduling());

        var overview = await handler.Handle(new GetJobOverviewQuery(24), CancellationToken.None);

        Assert.Equal(JobWorkerStatus.Online, overview.WorkerStatus);
        Assert.Equal(1, overview.WorkerOnlineCount);
        // 全角色在线数保留历史口径（含管理端自身）
        Assert.Equal(2, overview.OnlineInstances);
    }

    [Fact]
    public async Task 执行端运行态_Redis下worker全部失联应判offline()
    {
        var handler = BuildHandler([], instances: [Worker("w-1", online: false), Worker("w-2", online: false), Api("api-manager")],
            scheduling: RedisScheduling());

        var overview = await handler.Handle(new GetJobOverviewQuery(24), CancellationToken.None);

        Assert.Equal(JobWorkerStatus.Offline, overview.WorkerStatus);
        Assert.Equal(0, overview.WorkerOnlineCount);
        // 管理端自身在线不得掩盖执行端失联
        Assert.Equal(1, overview.OnlineInstances);
    }

    [Fact]
    public async Task 执行端运行态_Redis下无worker记录应判noRecord()
    {
        var handler = BuildHandler([], instances: [Api("api-manager")], scheduling: RedisScheduling());

        var overview = await handler.Handle(new GetJobOverviewQuery(24), CancellationToken.None);

        Assert.Equal(JobWorkerStatus.NoRecord, overview.WorkerStatus);
        Assert.Equal(0, overview.WorkerOnlineCount);
    }

    [Fact]
    public async Task 执行端运行态_单机注册表应判undetectable()
    {
        // InstanceRegistry=Single（默认）拿不到跨进程事实：无论注册表返回什么，都不给"离线/未启动"结论
        var handler = BuildHandler([], instances: [Worker("w-1", online: true)], scheduling: null);

        var overview = await handler.Handle(new GetJobOverviewQuery(24), CancellationToken.None);

        Assert.Equal(JobWorkerStatus.Undetectable, overview.WorkerStatus);
        Assert.Equal("Single", overview.InstanceRegistry);
        Assert.False(overview.UseAdoStore);
    }

    private static InstanceHeartbeatInfo Worker(string id, bool online)
        => new(id, "worker", Now, online);

    private static InstanceHeartbeatInfo Api(string id, bool online = true)
        => new(id, "api", Now, online);

    private static SchedulingOptions RedisScheduling(bool useAdoStore = false)
        => new() { InstanceRegistry = "Redis", UseAdoStore = useAdoStore };

    private GetJobOverviewQueryHandler BuildHandler(IReadOnlyList<JobScheduleItem> jobs,
        IReadOnlyList<InstanceHeartbeatInfo>? instances = null, SchedulingOptions? scheduling = null)
    {
        var scheduler = Substitute.For<IJobScheduler>();
        scheduler.GetJobsAsync(Arg.Any<CancellationToken>()).Returns(jobs);

        var registry = Substitute.For<IInstanceRegistry>();
        registry.GetInstancesAsync(Arg.Any<CancellationToken>())
            .Returns(instances ?? []);

        var unitOfWork = new UnitOfWorkManager(_fsql);
        return new GetJobOverviewQueryHandler(new ReadOnlyDatabase(unitOfWork.Orm, _fsql, unitOfWork),
            scheduler, registry, Options.Create(scheduling ?? new SchedulingOptions()), new FixedTimeProvider(Now));
    }

    /// <summary>固定时钟（业务代码禁止直接取当前时间，概览按注入时钟计算窗口）</summary>
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
