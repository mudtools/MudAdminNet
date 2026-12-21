using FreeSql;

using NSubstitute;

using Quartz;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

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
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
using MudAdmin.Domain.AI;
namespace MudAdmin.UnitTests.Ai.Memory;

/// <summary>
/// AI 长期记忆过期清理任务（docs/需求说明-05-AI.md FR-1.4，Sqlite 临时库）：
/// 到期记忆（含逻辑删除行）物理清除，长期/未到期记忆保留，重复执行幂等。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AiAgentMemoryCleanJobTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"mudadmin_ai_memory_clean_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiAgentMemoryCleanJobTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.GlobalFilter.Apply<MudAdmin.SharedKernel.Domain.LogicalDeleteEntity>("DelFlag",
            a => a.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure<SysAiAgentMemory>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    private async Task SeedAsync(DateTime? expireTime, string delFlag = "0")
    {
        await _fsql.Insert(new SysAiAgentMemory
        {
            UserId = 7,
            MemoryType = AiMemoryTypes.Fact,
            Content = "测试记忆",
            Importance = 5,
            ExpireTime = expireTime,
            DelFlag = delFlag
        }).ExecuteAffrowsAsync();
    }

    private AiAgentMemoryCleanJob CreateJob(bool memoryEnabled = true) => new(
        NullLogger<AiAgentMemoryCleanJob>.Instance,
        new ExponentialBackoffJobRetryPolicy(),
        new SysJobLogWriter(new MonitorLogStore(_fsql), NullLogger<SysJobLogWriter>.Instance),
        new MonitorCleanupStore(_fsql),
        TimeProvider.System,
        Options.Create(new AiOptions
        {
            Memory = new AiMemoryOptions { Enabled = memoryEnabled }
        }));

    private static IJobExecutionContext CreateContext()
    {
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<AiAgentMemoryCleanJob>()
            .WithIdentity("aiAgentMemoryClean", "mudadmin").Build());
        context.MergedJobDataMap.Returns([]);
        return context;
    }

    [Fact]
    public async Task 到期记忆应被物理清除且保留长期与未到期记忆()
    {
        await SeedAsync(DateTime.UtcNow.AddDays(-1));
        await SeedAsync(DateTime.UtcNow.AddDays(-1), delFlag: "1");
        await SeedAsync(null);
        await SeedAsync(DateTime.UtcNow.AddDays(1));

        await CreateJob().Execute(CreateContext());

        var rows = await _fsql.Select<SysAiAgentMemory>().DisableGlobalFilter()
            .OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.True(row.ExpireTime is null || row.ExpireTime > DateTime.UtcNow));
    }

    [Fact]
    public async Task 记忆开关关闭时应跳过且不删除数据()
    {
        await SeedAsync(DateTime.UtcNow.AddDays(-1));

        await CreateJob(memoryEnabled: false).Execute(CreateContext());

        // 开关关闭时任务自判无工作，不执行物理删除
        Assert.Equal(1, await _fsql.Select<SysAiAgentMemory>().DisableGlobalFilter().CountAsync());
    }

    [Fact]
    public async Task 重复执行应幂等()
    {
        await SeedAsync(DateTime.UtcNow.AddDays(-1));

        await CreateJob().Execute(CreateContext());
        await CreateJob().Execute(CreateContext());

        Assert.Equal(0, await _fsql.Select<SysAiAgentMemory>().DisableGlobalFilter().CountAsync());
    }
}
