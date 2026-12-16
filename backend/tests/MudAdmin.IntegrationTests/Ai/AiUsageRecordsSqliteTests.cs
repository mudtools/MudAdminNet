using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 用量明细读模型（免装数据库）：Sqlite 临时库承载 sys_ai_usage 真实映射，
/// 验证「模型 + 场景」过滤、历史空场景归入对话、父子调用标记、时间窗口与分页倒序。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiUsageRecordsSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_usage_records_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;

    public AiUsageRecordsSqliteTests(ITestOutputHelper output) => _output = output;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration);

        _provider = services.BuildServiceProvider();
        var fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        fsql.CodeFirst.SyncStructure<SysAiUsage>();
        Seed(fsql);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException ex)
        {
            _output.WriteLine($"临时库文件未能删除：{ex.Message}");
        }
    }

    [Fact]
    public async Task 应按模型与场景过滤且空场景归入对话()
    {
        var page = await QueryAsync(days: 7, modelKey: "m1", scene: "chat");

        // m1/chat：1 子调用行 + 2 父行（含历史空场景）；m1/index、m2 与窗口外记录不得混入
        Assert.Equal(3, page.Total);
        Assert.Equal([3L, 2L, 1L], page.Rows.Select(row => row.Id).ToArray());
        Assert.All(page.Rows, row => Assert.Equal("chat", row.Scene));
        Assert.All(page.Rows, row => Assert.Equal("m1-pro", row.ModelName));

        var subCall = page.Rows.Single(row => row.Id == 3);
        Assert.True(subCall.IsSubCall);
        Assert.Equal(999, subCall.InputTokens);
        Assert.Equal(888, subCall.OutputTokens);
        Assert.DoesNotContain(page.Rows, row => row.IsSubCall && row.Id != 3);
        Assert.All(page.Rows, row => Assert.Equal(DateTimeKind.Utc, row.CreateTime!.Value.Kind));

        var index = await QueryAsync(days: 7, modelKey: "m1", scene: "index");
        Assert.Equal([4L], index.Rows.Select(row => row.Id).ToArray());

        var retrieval = await QueryAsync(days: 7, modelKey: "m1", scene: "retrieval");
        Assert.Equal([6L], retrieval.Rows.Select(row => row.Id).ToArray());
    }

    [Fact]
    public async Task 应分页倒序且窗口外记录不返回()
    {
        var firstPage = await QueryAsync(days: 7, modelKey: "m1", scene: "chat", pageNum: 1, pageSize: 2);
        Assert.Equal(3, firstPage.Total);
        Assert.Equal([3L, 2L], firstPage.Rows.Select(row => row.Id).ToArray());

        var secondPage = await QueryAsync(days: 7, modelKey: "m1", scene: "chat", pageNum: 2, pageSize: 2);
        Assert.Equal(3, secondPage.Total);
        Assert.Equal([1L], secondPage.Rows.Select(row => row.Id).ToArray());

        // 窗口缩短后三天前的检索记录不在今日窗口内
        var todayOnly = await QueryAsync(days: 1, modelKey: "m1", scene: "retrieval");
        Assert.Equal(0, todayOnly.Total);
        Assert.Empty(todayOnly.Rows);
    }

    [Fact]
    public async Task 空模型键应跳过模型过滤并支持用户与部门过滤()
    {
        var fsql = _provider!.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        fsql.Insert(Row(8, "m2", "m2-pro", 1, 1, true, DateTime.UtcNow.AddMinutes(-5),
            userId: 2, deptId: 30)).ExecuteAffrows();

        var page = await QueryAsync(days: 7, modelKey: "  ", scene: "chat");
        Assert.Equal(5, page.Total);
        Assert.Equal([8L, 3L, 2L, 1L, 5L], page.Rows.Select(row => row.Id).ToArray());

        var byUser = await QueryAsync(days: 7, modelKey: "  ", scene: "chat", userId: 2);
        Assert.Equal([8L], byUser.Rows.Select(row => row.Id).ToArray());

        var byDept = await QueryAsync(days: 7, modelKey: "  ", scene: "chat", deptId: 30);
        Assert.Equal([8L], byDept.Rows.Select(row => row.Id).ToArray());
    }

    private static void Seed(IFreeSql fsql)
    {
        var now = DateTime.UtcNow;
        fsql.Insert(Row(1, "m1", "m1-pro", 10, 5, true, now.AddMinutes(-30))).ExecuteAffrows();
        // 历史行无场景：读侧必须归并到对话，而不是落进 null 分组
        fsql.Insert(Row(2, "m1", "m1-pro", 2, 1, true, now.AddMinutes(-20), scene: null)).ExecuteAffrows();
        // 子智能体调用：贡献 Token 且可下钻，但不计调用次数
        fsql.Insert(new SysAiUsage
        {
            Id = 3,
            UserId = 1,
            ModelKey = "m1",
            ModelName = "m1-pro",
            ParentTurnId = 1,
            Scene = "chat",
            InputTokens = 999,
            OutputTokens = 888,
            DurationMs = 50,
            Success = true,
            CreateTime = now.AddMinutes(-10)
        }).ExecuteAffrows();
        fsql.Insert(Row(4, "m1", "m1-pro", 0, 0, true, now.AddMinutes(-40), scene: "index")).ExecuteAffrows();
        fsql.Insert(Row(5, "m2", "m2-pro", 1, 1, true, now.AddMinutes(-50), scene: "chat")).ExecuteAffrows();
        fsql.Insert(Row(6, "m1", "m1-pro", 7, 3, false, now.AddDays(-3), scene: "retrieval")).ExecuteAffrows();
        fsql.Insert(Row(7, "m1", "m1-pro", 4, 2, true, now.AddDays(-10), scene: "chat")).ExecuteAffrows();
    }

    private static SysAiUsage Row(long id, string modelKey, string? modelName, int input, int output,
        bool success, DateTime createTime, string? scene = "chat", long userId = 1, long? deptId = null)
        => new()
        {
            Id = id,
            UserId = userId,
            DeptId = deptId,
            ModelKey = modelKey,
            ModelName = modelName,
            Scene = scene,
            InputTokens = input,
            OutputTokens = output,
            DurationMs = 100,
            Success = success,
            CreateTime = createTime
        };

    private async Task<PageResult<AiUsageRecord>> QueryAsync(int days, string modelKey, string? scene,
        int pageNum = 1, int pageSize = 20, long? userId = null, long? deptId = null)
    {
        var handler = new GetAiUsageRecordsQueryHandler(
            _provider!.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey),
            TimeProvider.System,
            Options.Create(new DisplayOptions()));
        // 具名传参：查询记录在 Scene 之后还有 UserId / DeptId，位置传参会把分页参数错配成过滤条件
        return await handler.Handle(new GetAiUsageRecordsQuery(days, modelKey, scene,
            UserId: userId, DeptId: deptId, PageNum: pageNum, PageSize: pageSize), CancellationToken.None);
    }
}
