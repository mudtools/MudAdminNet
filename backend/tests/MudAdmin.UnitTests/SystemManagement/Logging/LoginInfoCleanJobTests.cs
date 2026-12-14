using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using Quartz;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Domain;

using RetentionOptions = MudAdmin.SharedKernel.Options.RetentionOptions;

using MudAdmin.UnitTests.Testing;

namespace MudAdmin.UnitTests.SystemManagement.Logging;

/// <summary>
/// 登录日志清理任务测试（docs/需求说明-01-系统基础设施.md，Sqlite 临时库）：
/// 保留期清理、≤0 跳过、分批删除不误伤未超期记录、重复执行幂等。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class LoginInfoCleanJobTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_logininfo_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public LoginInfoCleanJobTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysLoginInfo>();
        _fsql.CodeFirst.SyncStructure<SysJobLog>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);

        var now = DateTime.UtcNow;
        _fsql.Insert(new List<SysLoginInfo>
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

    private static SysLoginInfo NewRow(long infoId, DateTime loginTime) => new()
    {
        InfoId = infoId,
        UserName = "tester",
        ClientKey = "mud-admin-2026",
        DeviceType = "pc",
        Ipaddr = "127.0.0.1",
        LoginLocation = "内网IP",
        Browser = "Chrome",
        Os = "Windows",
        Status = "0",
        Msg = "登录成功",
        LoginTime = loginTime
    };

    private LoginInfoCleanJob CreateJob(int retentionDays) => new(
        NullLogger<LoginInfoCleanJob>.Instance,
        new ExponentialBackoffJobRetryPolicy(),
        new SysJobLogWriter(new MonitorLogStore(_fsql), NullLogger<SysJobLogWriter>.Instance),
        new MonitorCleanupStore(_fsql),
        Options.Create(new RetentionOptions { LoginLogDays = retentionDays }),
        TimeProvider.System);

    private static IJobExecutionContext CreateContext()
    {
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<LoginInfoCleanJob>()
            .WithIdentity("loginInfoClean", "mudadmin").Build());
        context.MergedJobDataMap.Returns([]);
        return context;
    }

    [Fact]
    public async Task 超期日志应按保留期清理()
    {
        await CreateJob(180).Execute(CreateContext());

        var remaining = await _fsql.Select<SysLoginInfo>().ToListAsync(a => a.InfoId);
        Assert.Equal([3L, 4L, 5L], remaining.OrderBy(a => a).ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    public async Task 保留期非正应跳过清理(int retentionDays)
    {
        await CreateJob(retentionDays).Execute(CreateContext());

        var remaining = await _fsql.Select<SysLoginInfo>().ToListAsync(a => a.InfoId);
        Assert.Equal(5, remaining.Count);
    }

    [Fact]
    public async Task 重复执行应幂等且不误删()
    {
        await CreateJob(180).Execute(CreateContext());
        await CreateJob(180).Execute(CreateContext());

        var remaining = await _fsql.Select<SysLoginInfo>().ToListAsync(a => a.InfoId);
        Assert.Equal(3, remaining.Count);
    }

    [Fact]
    public async Task 单批超过方言参数上限时应分批删净()
    {
        var rows = Enumerable.Range(1000, 1200)
            .Select(id => NewRow(id, DateTime.UtcNow.AddDays(-400)))
            .ToList();
        foreach (var chunk in rows.Chunk(100))
        {
            await _fsql.Insert(chunk.ToList()).ExecuteAffrowsAsync();
        }

        await CreateJob(180).Execute(CreateContext());

        var remaining = await _fsql.Select<SysLoginInfo>().ToListAsync(a => a.InfoId);
        Assert.Equal([3L, 4L, 5L], remaining.OrderBy(a => a).ToArray());
    }
}
