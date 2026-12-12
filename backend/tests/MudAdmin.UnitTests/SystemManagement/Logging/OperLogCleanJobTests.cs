using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using Quartz;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Domain;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SystemManagement.Logging;

/// <summary>
/// 操作日志清理任务测试（docs/需求说明-01-系统基础设施.md，Sqlite 临时库）：
/// 保留期清理、≤0 跳过、分批删除不误伤未超期记录、重复执行幂等。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class OperLogCleanJobTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_operlog_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public OperLogCleanJobTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysOperLog>();
        _fsql.CodeFirst.SyncStructure<SysJobLog>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);

        var now = DateTime.UtcNow;
        _fsql.Insert(new List<SysOperLog>
        {
            NewRow(1, now.AddDays(-400)),
            NewRow(2, now.AddDays(-200)),
            NewRow(3, now.AddDays(-30)),
            NewRow(4, now.AddHours(-1)),
            NewRow(5, now)
        }).ExecuteAffrows();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    private static SysOperLog NewRow(long operId, DateTime operTime) => new()
    {
        OperId = operId,
        Title = "测试模块",
        BusinessType = 1,
        Status = 0,
        OperTime = operTime,
        CostTime = 1
    };

    private OperLogCleanJob CreateJob(int retentionDays) => new(
        NullLogger<OperLogCleanJob>.Instance,
        new ExponentialBackoffJobRetryPolicy(),
        new SysJobLogWriter(new MonitorLogStore(_fsql), NullLogger<SysJobLogWriter>.Instance),
        new MonitorCleanupStore(_fsql),
        Options.Create(new SchedulingOptions { OperLogRetentionDays = retentionDays }),
        TimeProvider.System);

    private static IJobExecutionContext CreateContext()
    {
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<OperLogCleanJob>()
            .WithIdentity("operLogClean", "mudadmin").Build());
        context.MergedJobDataMap.Returns([]);
        return context;
    }

    [Fact]
    public async Task 超期日志应按保留期清理()
    {
        await CreateJob(180).Execute(CreateContext());

        var remaining = await _fsql.Select<SysOperLog>().ToListAsync(a => a.OperId);
        Assert.Equal([3L, 4L, 5L], remaining.OrderBy(a => a).ToArray());
    }

    [Fact]
    public async Task 保留期非正应跳过清理()
    {
        await CreateJob(0).Execute(CreateContext());

        var remaining = await _fsql.Select<SysOperLog>().ToListAsync(a => a.OperId);
        Assert.Equal(5, remaining.Count);
    }

    [Fact]
    public async Task 重复执行应幂等且不误删()
    {
        await CreateJob(180).Execute(CreateContext());
        await CreateJob(180).Execute(CreateContext());

        var remaining = await _fsql.Select<SysOperLog>().ToListAsync(a => a.OperId);
        Assert.Equal(3, remaining.Count);
    }

    [Fact]
    public async Task 单批超过方言参数上限时应分批删净()
    {
        // 一次 1200 条超期日志：若按 ids.Contains 删除会拼出超过 SQLite 999 变量上限的 IN 子句
        var rows = Enumerable.Range(1000, 1200)
            .Select(id => NewRow(id, DateTime.UtcNow.AddDays(-400)))
            .ToList();
        foreach (var chunk in rows.Chunk(100))
        {
            await _fsql.Insert(chunk.ToList()).ExecuteAffrowsAsync();
        }

        await CreateJob(180).Execute(CreateContext());

        var remaining = await _fsql.Select<SysOperLog>().ToListAsync(a => a.OperId);
        Assert.Equal([3L, 4L, 5L], remaining.OrderBy(a => a).ToArray());
    }

    [Fact]
    public async Task 不应误删调度执行日志()
    {
        await _fsql.Insert(new SysJobLog
        {
            JobLogId = 1,
            JobName = "jobLogClean",
            JobGroup = "mudadmin",
            ExecutorName = "jobLogClean",
            Status = "0",
            StartTime = DateTime.UtcNow.AddDays(-400)
        }).ExecuteAffrowsAsync();

        await CreateJob(180).Execute(CreateContext());

        // 清理任务自身也会落一条执行日志（雪花主键），只核对种子行未被误删
        Assert.Equal(1, await _fsql.Select<SysJobLog>().Where(a => a.JobLogId == 1).CountAsync());
    }
}
