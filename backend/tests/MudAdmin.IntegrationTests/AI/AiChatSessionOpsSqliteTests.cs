using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 对话记录运维读模型（免装数据库）：sqlite 临时库验证跨用户会话列表的过滤、排除口径与详情轮次读取。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiChatSessionOpsSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_chat_ops_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IAiChatSessionStore _store = null!;
    private IFreeSql _fsql = null!;

    public AiChatSessionOpsSqliteTests(ITestOutputHelper output) => _output = output;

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
        services.AddScoped<MudAdmin.Application.AI.Ports.IAiContextBudgetPlanner,
            MudAdmin.Application.AI.AiContextBudgetPlanner>();

        _provider = services.BuildServiceProvider();
        _fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysAiChatSession>();
        _fsql.CodeFirst.SyncStructure<SysAiChatTurn>();
        _fsql.CodeFirst.SyncStructure<SysUser>();
        _store = _provider.GetRequiredService<IAiChatSessionStore>();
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
    public async Task 对话记录列表应排除自动运行与子智能体会话并支持关键词与时间过滤()
    {
        var baseTime = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        await InsertUserAsync(1, "zhangsan", "张三");
        await InsertUserAsync(2, "lisi", "李四");
        await InsertSessionAsync(11, "s-normal-1", 1, "每日经营简报", baseTime.AddHours(1), agentId: 5);
        await InsertSessionAsync(12, "s-normal-2", 2, "制度问答", baseTime.AddHours(2), agentId: 6);
        await InsertSessionAsync(13, "s-automated", 1, "自动任务会话", baseTime.AddHours(3), automated: true);
        await InsertSessionAsync(14, "s-subagent", 1, "子智能体会话", baseTime.AddHours(4), subAgent: true);
        await InsertTurnAsync(11, 1, 0);
        await InsertTurnAsync(11, 2, 0);

        var all = await _store.ListForOpsAsync(new AiChatSessionOpsFilter());
        Assert.Equal(2, all.Total);
        Assert.Equal(["s-normal-2", "s-normal-1"], all.Rows.Select(item => item.SessionId).ToArray());

        var byUser = await _store.ListForOpsAsync(new AiChatSessionOpsFilter(Keyword: "张三"));
        var hit = Assert.Single(byUser.Rows);
        Assert.Equal("s-normal-1", hit.SessionId);
        Assert.Equal("zhangsan", hit.UserName);
        Assert.Equal("张三", hit.UserNickName);

        var byTitle = await _store.ListForOpsAsync(new AiChatSessionOpsFilter(Keyword: "制度"));
        Assert.Equal("s-normal-2", Assert.Single(byTitle.Rows).SessionId);

        var byAgent = await _store.ListForOpsAsync(new AiChatSessionOpsFilter(AgentId: 5));
        Assert.Equal("s-normal-1", Assert.Single(byAgent.Rows).SessionId);

        var byRange = await _store.ListForOpsAsync(new AiChatSessionOpsFilter(
            BeginUtc: baseTime.AddHours(2), EndExclusiveUtc: baseTime.AddHours(3)));
        Assert.Equal("s-normal-2", Assert.Single(byRange.Rows).SessionId);
    }

    [Fact]
    public async Task 对话记录详情应返回会话头部与轮次消息且缺失会话返回空()
    {
        await InsertUserAsync(1, "zhangsan", "张三");
        await InsertSessionAsync(21, "s-detail", 1, "详情会话", new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));
        await InsertTurnAsync(21, 1, 0);
        await InsertTurnAsync(21, 2, 0);

        var detail = await _store.GetForOpsAsync("s-detail", 50);
        Assert.NotNull(detail);
        Assert.Equal("zhangsan", detail!.UserName);
        Assert.Equal(2, detail.Turns.Count);
        Assert.Equal(["user", "assistant"], detail.Turns.Select(turn => turn.Role).ToArray());

        Assert.Null(await _store.GetForOpsAsync("s-missing", 50));
    }

    private Task<int> InsertUserAsync(long userId, string userName, string nickName)
        => _fsql.Insert(new SysUser
        {
            UserId = userId,
            UserName = userName,
            NickName = nickName,
            Status = "0",
        }).ExecuteAffrowsAsync();

    private Task<int> InsertSessionAsync(long id, string sessionId, long userId, string title, DateTime lastMessageAt,
        long? agentId = null, bool automated = false, bool subAgent = false)
        => _fsql.Insert(new SysAiChatSession
        {
            Id = id,
            SessionId = sessionId,
            UserId = userId,
            Title = title,
            ModelKey = "gpt-test",
            AgentId = agentId,
            ScopeKind = AiChatScopeKinds.Agent,
            IsAutomatedRun = automated,
            IsSubAgentThread = subAgent,
            TurnCount = 2,
            LastMessageAt = lastMessageAt,
            CreateTime = lastMessageAt,
            UpdateTime = lastMessageAt,
        }).ExecuteAffrowsAsync();

    private Task<int> InsertTurnAsync(long sessionPk, int seq, int generation)
        => _fsql.Insert(new SysAiChatTurn
        {
            Id = sessionPk * 100 + seq,
            SessionPk = sessionPk,
            Seq = seq,
            ContextGeneration = generation,
            Role = seq == 1 ? SysAiChatTurn.RoleUser : SysAiChatTurn.RoleAssistant,
            Content = $"{sessionPk}-{seq}",
            CreateTime = new DateTime(2026, 1, 3, 0, 0, seq, DateTimeKind.Utc),
            UpdateTime = new DateTime(2026, 1, 3, 0, 0, seq, DateTimeKind.Utc),
        }).ExecuteAffrowsAsync();
}
