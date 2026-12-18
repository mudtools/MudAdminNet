using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.Ai;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;

namespace MudAdmin.UnitTests.Ai.Usage;

/// <summary>
/// 用量总览读模型口径单测（model / user / dept 三维度共用骨架）：
/// 调用数与失败数只计父行、token 含子轮全量汇总、空场景归并到对话、降级独立计数。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AiUsageQueryHandlerTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-ai-usage-overview-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly GetAiUsageOverviewQueryHandler _handler;

    public AiUsageQueryHandlerTests()
    {
        SnowflakeId.Initialize();
        var clock = new FakeClock(T0);

        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(true)
            .UseNoneCommandParameter(true)
            .Build();

        AuditAop.Register(_fsql, clock);
        _fsql.ConfigureCoreEntityMappings();

        _handler = new GetAiUsageOverviewQueryHandler(_fsql, clock,
            Options.Create(new DisplayOptions { TimeZone = "UTC" }));
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库文件被占用时忽略
        }
    }

    /// <summary>
    /// 种子：m-a/用户100/部门200 有 1 次成功 + 1 次失败 + 1 条子轮；
    /// m-b/用户101/部门201 有 1 次成功 + 1 次空场景降级成功。
    /// </summary>
    private async Task SeedAsync()
    {
        await _fsql.Insert(Row(1, 100, 200, "m-a", "模型A", true, 10, 5, 100)).ExecuteAffrowsAsync();
        await _fsql.Insert(Row(2, 100, 200, "m-a", "模型A", false, 0, 0, 50)).ExecuteAffrowsAsync();
        await _fsql.Insert(Row(3, 101, 201, "m-b", "模型B", true, 20, 10, 200)).ExecuteAffrowsAsync();
        // 子轮：只贡献 token，不计调用数/失败数/耗时
        var sub = Row(4, 100, 200, "m-a", "模型A", true, 7, 3, 10);
        sub.ParentTurnId = 1;
        await _fsql.Insert(sub).ExecuteAffrowsAsync();
        // 空场景归并到对话 + 降级来源
        var degraded = Row(5, 101, 201, "m-b", "模型B", true, 5, 5, 30);
        degraded.Scene = null;
        degraded.DegradedFrom = "m-x";
        await _fsql.Insert(degraded).ExecuteAffrowsAsync();
    }

    private static SysAiUsage Row(long id, long userId, long? deptId, string modelKey, string? modelName,
        bool success, int input, int output, int durationMs)
        => new()
        {
            Id = id,
            UserId = userId,
            DeptId = deptId,
            ModelKey = modelKey,
            ModelName = modelName,
            Scene = AiUsageScenes.Chat,
            Success = success,
            InputTokens = input,
            OutputTokens = output,
            DurationMs = durationMs,
            CreateTime = T0.AddDays(-1).UtcDateTime
        };

    [Fact]
    public async Task 模型维度应按模型聚合且子轮只贡献token()
    {
        await SeedAsync();

        var overview = await _handler.Handle(new GetAiUsageOverviewQuery(7, "model"), CancellationToken.None);

        Assert.Equal(4, overview.TotalCalls);
        Assert.Equal(1, overview.Failures);
        Assert.Equal(1, overview.DegradedCalls);
        Assert.Equal(42, overview.InputTokens);
        Assert.Equal(23, overview.OutputTokens);

        var modelA = Assert.Single(overview.Items, item => item.ModelKey == "m-a");
        Assert.Equal(2, modelA.Calls);
        Assert.Equal(1, modelA.Failures);
        Assert.Equal(17, modelA.InputTokens);
        Assert.Equal(8, modelA.OutputTokens);
        Assert.Equal(75, modelA.AvgDurationMs);
        Assert.Equal("模型A", modelA.ModelName);
        Assert.Equal(AiUsageScenes.Chat, modelA.Scene);
        Assert.Null(modelA.UserId);
        Assert.Null(modelA.DeptId);
    }

    [Fact]
    public async Task 用户维度应按用户聚合身份回填()
    {
        await SeedAsync();

        var overview = await _handler.Handle(new GetAiUsageOverviewQuery(7, "user"), CancellationToken.None);

        var user100 = Assert.Single(overview.Items, item => item.UserId == 100);
        Assert.Equal(2, user100.Calls);
        Assert.Equal(1, user100.Failures);
        Assert.Equal(17, user100.InputTokens);
        Assert.Equal(8, user100.OutputTokens);
        Assert.Null(user100.ModelKey);
        Assert.Null(user100.DeptId);

        var user101 = Assert.Single(overview.Items, item => item.UserId == 101);
        Assert.Equal(2, user101.Calls);
        Assert.Equal(25, user101.InputTokens);
        Assert.Equal(15, user101.OutputTokens);
    }

    [Fact]
    public async Task 部门维度空部门应回填为空()
    {
        await SeedAsync();
        var noDept = Row(6, 102, null, "m-c", "模型C", true, 1, 1, 1);
        await _fsql.Insert(noDept).ExecuteAffrowsAsync();

        var overview = await _handler.Handle(new GetAiUsageOverviewQuery(7, "dept"), CancellationToken.None);

        var dept200 = Assert.Single(overview.Items, item => item.DeptId == 200);
        Assert.Equal(2, dept200.Calls);
        Assert.Equal(17, dept200.InputTokens);
        Assert.Null(dept200.ModelKey);
        Assert.Null(dept200.UserId);

        var dept201 = Assert.Single(overview.Items, item => item.DeptId == 201);
        Assert.Equal(2, dept201.Calls);
        Assert.Equal(25, dept201.InputTokens);

        // 缺失部门快照的行聚合成一行，身份字段保持为空
        var emptyDept = Assert.Single(overview.Items, item => item.DeptId is null);
        Assert.Equal(1, emptyDept.Calls);
        Assert.Equal(1, emptyDept.InputTokens);
    }

    [Fact]
    public async Task 三维度总调用数与失败数应一致()
    {
        await SeedAsync();

        var model = await _handler.Handle(new GetAiUsageOverviewQuery(7, "model"), CancellationToken.None);
        var user = await _handler.Handle(new GetAiUsageOverviewQuery(7, "user"), CancellationToken.None);
        var dept = await _handler.Handle(new GetAiUsageOverviewQuery(7, "dept"), CancellationToken.None);

        Assert.Equal(model.TotalCalls, user.TotalCalls);
        Assert.Equal(model.TotalCalls, dept.TotalCalls);
        Assert.Equal(model.Failures, user.Failures);
        Assert.Equal(model.Failures, dept.Failures);
        Assert.Equal(model.InputTokens, user.InputTokens);
        Assert.Equal(model.InputTokens, dept.InputTokens);
        Assert.Equal(model.OutputTokens, user.OutputTokens);
        Assert.Equal(model.OutputTokens, dept.OutputTokens);
        Assert.Equal(model.DegradedCalls, user.DegradedCalls);
        Assert.Equal(model.DegradedCalls, dept.DegradedCalls);
    }
}

/// <summary>固定时钟（仅提供读取值，不依赖真实系统时间）。</summary>
internal sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => start;
}
