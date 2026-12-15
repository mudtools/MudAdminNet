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
using MudAdmin.SharedKernel.Options;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 用量总览读模型（免装数据库）：Sqlite 临时库承载 sys_ai_usage 真实映射，验证「模型 + 场景」分组、
/// 历史空场景按对话归并、父行计数与子轮 token 口径在加列后保持正确。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiUsageOverviewSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_usage_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;

    public AiUsageOverviewSqliteTests(ITestOutputHelper output) => _output = output;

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
    public async Task 应按模型与场景分组且空场景归入对话()
    {
        var overview = await QueryAsync(7);

        // m1 的 chat 两行（含历史空场景）+ index + retrieval，m2 的 memory，共 4 个汇总行
        Assert.Equal(4, overview.Items.Count);

        var chat = overview.Items.Single(item => item.ModelKey == "m1" && item.Scene == "chat");
        Assert.Equal(2, chat.Calls);
        // 父行 token 之外还要并入子智能体行的 token
        Assert.Equal(10 + 2 + 999, chat.InputTokens);
        Assert.Equal(5 + 1 + 888, chat.OutputTokens);

        var index = overview.Items.Single(item => item.ModelKey == "m1" && item.Scene == "index");
        Assert.Equal(1, index.Calls);

        var retrieval = overview.Items.Single(item => item.ModelKey == "m1" && item.Scene == "retrieval");
        Assert.Equal(1, retrieval.Failures);

        var memory = overview.Items.Single(item => item.ModelKey == "m2" && item.Scene == "memory");
        Assert.Equal(1, memory.Calls);

        // 调用次数只计父行：子轮不重复计数
        Assert.Equal(5, overview.TotalCalls);
    }

    private static void Seed(IFreeSql fsql)
    {
        var now = DateTime.UtcNow;
        fsql.Insert(Row(1, "m1", 10, 5, success: true, now)).ExecuteAffrows();
        // 历史行无场景：读侧必须归并到对话，而不是落进 null 分组
        fsql.Insert(Row(2, "m1", 2, 1, success: true, now, scene: null)).ExecuteAffrows();
        fsql.Insert(Row(3, "m1", 0, 0, success: true, now, userId: 2, scene: "index")).ExecuteAffrows();
        fsql.Insert(Row(4, "m1", 0, 0, success: false, now, userId: 2, scene: "retrieval")).ExecuteAffrows();
        fsql.Insert(Row(5, "m2", 0, 0, success: true, now, userId: 3, scene: "memory")).ExecuteAffrows();
        // 子智能体调用：token 计入模型汇总，但不算一次用户请求
        fsql.Insert(new SysAiUsage
        {
            Id = 6,
            UserId = 1,
            ModelKey = "m1",
            ParentTurnId = 1,
            InputTokens = 999,
            OutputTokens = 888,
            DurationMs = 50,
            Success = true,
            CreateTime = now
        }).ExecuteAffrows();
    }

    private static SysAiUsage Row(long id, string modelKey, int input, int output, bool success, DateTime now,
        long userId = 1, string? scene = "chat")
        => new()
        {
            Id = id,
            UserId = userId,
            ModelKey = modelKey,
            Scene = scene,
            InputTokens = input,
            OutputTokens = output,
            DurationMs = 100,
            Success = success,
            CreateTime = now
        };

    private async Task<AiUsageOverview> QueryAsync(int days)
    {
        var handler = new GetAiUsageOverviewQueryHandler(
            _provider!.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey),
            TimeProvider.System,
            Options.Create(new DisplayOptions()));
        return await handler.Handle(new GetAiUsageOverviewQuery(days), CancellationToken.None);
    }
}
