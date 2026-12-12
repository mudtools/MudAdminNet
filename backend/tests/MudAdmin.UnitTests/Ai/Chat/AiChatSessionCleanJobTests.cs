using FreeSql;

using NSubstitute;

using Quartz;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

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

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// AI 会话清理任务测试（docs/需求说明-05-AI.md，Sqlite 临时库）：
/// 按最后消息时间批量清除超期会话与轮次、包含已逻辑删除的会话、保留期 ≤0 跳过、重复执行幂等。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AiChatSessionCleanJobTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_session_clean_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiChatSessionCleanJobTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        // 与生产同口径：清理任务必须用 DisableGlobalFilter 才能扫到已逻辑删除的会话
        _fsql.GlobalFilter.Apply<MudAdmin.SharedKernel.Domain.LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure<SysAiChatSession>();
        _fsql.CodeFirst.SyncStructure<SysAiChatTurn>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    /// <summary>插入一个会话及两条轮次（<paramref name="deleted"/>=true 时逻辑删除会话）</summary>
    private async Task<long> SeedAsync(string sessionId, DateTime lastMessageAt, bool deleted = false)
    {
        var session = new SysAiChatSession
        {
            UserId = 7,
            SessionId = sessionId,
            ModelKey = "gpt-test",
            Title = sessionId,
            TurnCount = 1,
            LastMessageAt = lastMessageAt,
            DelFlag = deleted ? "1" : "0"
        };
        await _fsql.Insert(session).ExecuteAffrowsAsync();
        await _fsql.Insert(new[]
        {
            new SysAiChatTurn { SessionPk = session.Id, Seq = 1, Role = SysAiChatTurn.RoleUser, Content = "问题" },
            new SysAiChatTurn { SessionPk = session.Id, Seq = 2, Role = SysAiChatTurn.RoleAssistant, Content = "回答" }
        }).ExecuteAffrowsAsync();
        return session.Id;
    }

    private AiChatSessionCleanJob CreateJob(int retentionDays) => new(
        NullLogger<AiChatSessionCleanJob>.Instance,
        new ExponentialBackoffJobRetryPolicy(),
        new SysJobLogWriter(new MonitorLogStore(_fsql), NullLogger<SysJobLogWriter>.Instance),
        new MonitorCleanupStore(_fsql),
        Options.Create(new SchedulingOptions { AiChatSessionRetentionDays = retentionDays }),
        TimeProvider.System);

    private static IJobExecutionContext CreateContext()
    {
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<AiChatSessionCleanJob>()
            .WithIdentity("aiChatSessionClean", "mudadmin").Build());
        context.MergedJobDataMap.Returns([]);
        return context;
    }

    [Fact]
    public async Task 超期会话与轮次应被物理清除()
    {
        var old = await SeedAsync("old", DateTime.UtcNow.AddDays(-400));
        var recent = await SeedAsync("recent", DateTime.UtcNow.AddDays(-1));

        await CreateJob(90).Execute(CreateContext());

        var sessions = await _fsql.Select<SysAiChatSession>().DisableGlobalFilter().ToListAsync(a => a.Id);
        Assert.Equal([recent], sessions.ToArray());
        Assert.Equal(0, await _fsql.Select<SysAiChatTurn>().Where(a => a.SessionPk == old).CountAsync());
        Assert.Equal(2, await _fsql.Select<SysAiChatTurn>().Where(a => a.SessionPk == recent).CountAsync());
    }

    [Fact]
    public async Task 已逻辑删除的超期会话也应物理清除()
    {
        await SeedAsync("deleted-old", DateTime.UtcNow.AddDays(-400), deleted: true);

        await CreateJob(90).Execute(CreateContext());

        Assert.Equal(0, await _fsql.Select<SysAiChatSession>().DisableGlobalFilter().CountAsync());
        Assert.Equal(0, await _fsql.Select<SysAiChatTurn>().CountAsync());
    }

    [Fact]
    public async Task 保留期非正应跳过清理()
    {
        await SeedAsync("old", DateTime.UtcNow.AddDays(-400));

        await CreateJob(0).Execute(CreateContext());

        Assert.Equal(1, await _fsql.Select<SysAiChatSession>().CountAsync());
    }

    [Fact]
    public async Task 重复执行应幂等()
    {
        await SeedAsync("old", DateTime.UtcNow.AddDays(-400));

        await CreateJob(90).Execute(CreateContext());
        await CreateJob(90).Execute(CreateContext());

        Assert.Equal(0, await _fsql.Select<SysAiChatSession>().DisableGlobalFilter().CountAsync());
    }
}
