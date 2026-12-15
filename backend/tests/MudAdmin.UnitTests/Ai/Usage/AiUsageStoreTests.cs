using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Ai.Usage;

/// <summary>
/// AI 用量存储与配额计数（docs/需求说明-05-AI.md）：
/// 用 sqlite 离线验证真实实体映射（<c>sys_ai_usage</c> 列名/类型）+ 追加写 + "今天"窗口计数。
/// 配额是企业级正确性需求（超限必须真的挡住），因此计数口径必须有测试钉住。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AiUsageStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-ai-usage-{Guid.NewGuid():N}.db");

    private readonly IFreeSql _fsql;

    private readonly AiUsageStore _store;

    private readonly TimeProvider _timeProvider = TimeProvider.System;

    public AiUsageStoreTests()
    {
        SnowflakeId.Initialize();

        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(true)
            .UseNoneCommandParameter(true)
            .Build();

        AuditAop.Register(_fsql, _timeProvider);
        // 走真实映射：验证 sys_ai_usage 的列名（is_stream 等）与索引声明能被 CodeFirst 接受
        _fsql.ConfigureCoreEntityMappings();

        _store = new AiUsageStore(_fsql, _timeProvider, Options.Create(new DisplayOptions()));
    }

    [Fact]
    public async Task 配额计数只统计成功调用()
    {
        await _store.RecordAsync(Entry(7, "deepseek-chat", success: true));
        await _store.RecordAsync(Entry(7, "deepseek-chat", success: false));

        // 失败调用的 Redis 预扣已在调用方归还，DB 兜底计数不能把失败行算进配额
        Assert.Equal(1, await _store.CountTodayAsync(7, "deepseek-chat"));
    }

    [Fact]
    public async Task 计数应隔离用户与模型()
    {
        await _store.RecordAsync(Entry(7, "deepseek-chat", success: true));
        await _store.RecordAsync(Entry(8, "deepseek-chat", success: true));
        await _store.RecordAsync(Entry(7, "qwen-plus", success: true));

        Assert.Equal(1, await _store.CountTodayAsync(7, "deepseek-chat"));
        Assert.Equal(1, await _store.CountTodayAsync(8, "deepseek-chat"));
        Assert.Equal(1, await _store.CountTodayAsync(7, "qwen-plus"));
        Assert.Equal(0, await _store.CountTodayAsync(9, "deepseek-chat"));
    }

    [Fact]
    public async Task 昨天及更早的记录不计入今日配额()
    {
        await _store.RecordAsync(Entry(7, "deepseek-chat", success: true));
        // 显式给 CreateTime：审计 AOP 只在 null 时回填
        await _fsql.Insert(new SysAiUsage
        {
            UserId = 7,
            ModelKey = "deepseek-chat",
            ModelName = "deepseek-chat",
            Success = true,
            CreateTime = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-2)
        }).ExecuteAffrowsAsync();

        Assert.Equal(1, await _store.CountTodayAsync(7, "deepseek-chat"));
    }

    [Fact]
    public async Task 用量行应如实落库并使用真实映射列名()
    {
        await _store.RecordAsync(new AiUsageEntry(7, 66, "deepseek-chat", "deepseek-chat", "s1", "qwen-plus",
            120, 34, 1500, true, true));

        var row = await _fsql.Select<SysAiUsage>().Where(a => a.UserId == 7).FirstAsync();
        Assert.NotNull(row);
        Assert.Equal("deepseek-chat", row!.ModelKey);
        Assert.Equal("qwen-plus", row.DegradedFrom);
        Assert.Equal(66, row.DeptId);
        Assert.Equal(120, row.InputTokens);
        Assert.Equal(34, row.OutputTokens);
        Assert.Equal(1500, row.DurationMs);
        Assert.True(row.Success);
        Assert.True(row.Stream);
        Assert.NotNull(row.CreateTime);
        Assert.NotEqual(0, row.Id);
    }

    [Fact]
    public async Task 父子轮归因字段应如实落库且显式主键不被雪花覆盖()
    {
        const long parentTurnId = 1_761_900_000_000_000_001;
        const long childTurnId = 1_761_900_000_000_000_002;
        await _store.RecordAsync(new AiUsageEntry(7, null, "deepseek-chat", "deepseek-chat", "s1", null,
            10, 5, 100, true, false, childTurnId, parentTurnId, 77, 3));

        var row = await _fsql.Select<SysAiUsage>().Where(a => a.Id == childTurnId).FirstAsync();
        Assert.Equal(parentTurnId, row.ParentTurnId);
        Assert.Equal(77, row.SubAgentId);
        Assert.Equal(3, row.Depth);
        Assert.Equal(childTurnId, row.Id);

        // 顶层请求归因字段保持空/零，不被误填
        await _store.RecordAsync(new AiUsageEntry(8, null, "deepseek-chat", "deepseek-chat", "s2", null,
            1, 1, 10, true, false));
        var root = await _fsql.Select<SysAiUsage>().Where(a => a.UserId == 8).FirstAsync();
        Assert.Null(root.ParentTurnId);
        Assert.Null(root.SubAgentId);
        Assert.Equal(0, root.Depth);
    }

    [Fact]
    public async Task 场景列应如实落库且缺省归并为对话()
    {
        await _store.RecordAsync(new AiUsageEntry(7, null, "embed", "embed-model", null, null,
            0, 0, 5, true, false, Scene: AiUsageScenes.Index));
        // 不传场景（如对话链路）必须落 chat，而不是 null
        await _store.RecordAsync(new AiUsageEntry(8, null, "chat", "chat-model", null, null,
            1, 1, 5, true, false));

        var indexed = await _fsql.Select<SysAiUsage>().Where(a => a.UserId == 7).FirstAsync();
        Assert.Equal(AiUsageScenes.Index, indexed.Scene);
        var chat = await _fsql.Select<SysAiUsage>().Where(a => a.UserId == 8).FirstAsync();
        Assert.Equal(AiUsageScenes.Chat, chat.Scene);
    }

    [Fact]
    public async Task token计数只统计成功行且按当日窗口()
    {
        await _store.RecordAsync(Entry(7, "deepseek-chat", success: true, input: 100, output: 20));
        await _store.RecordAsync(Entry(7, "deepseek-chat", success: false, input: 1000, output: 1000));

        // 失败行不纳入 token 兜底计数（与次数口径一致）
        Assert.Equal(120, await _store.SumTodayTokensAsync(7, "deepseek-chat"));
        Assert.Equal(0, await _store.SumTodayTokensAsync(9, "deepseek-chat"));
    }

    private static AiUsageEntry Entry(long userId, string modelKey, bool success,
        int input = 0, int output = 0)
        => new(userId, null, modelKey, modelKey, null, null, input, output, 10, success, false);

    public void Dispose()
    {
        _fsql.Dispose();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时文件清理失败不影响测试结论
        }
    }
}
