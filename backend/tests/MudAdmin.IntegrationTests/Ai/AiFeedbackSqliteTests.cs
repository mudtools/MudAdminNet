using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

using NSubstitute;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 回答反馈持久化与读模型（免装数据库）：Sqlite 临时库承载 sys_ai_chat_session / sys_ai_chat_turn 真实映射，
/// 验证反馈 upsert、越权同语义、幂等清空、历史回读映射，以及总览/明细的窗口、筛选、分页与名称回填口径。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiFeedbackSqliteTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);

    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_feedback_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;

    public AiFeedbackSqliteTests(ITestOutputHelper output) => _output = output;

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
        // 会话存储依赖上下文预算端口（纯函数算法），测试只关心持久化映射，单独补齐该实现即可
        services.AddScoped<MudAdmin.Application.Ai.Ports.IAiContextBudgetPlanner,
            MudAdmin.Application.Ai.AiContextBudgetPlanner>();

        _provider = services.BuildServiceProvider();
        var fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        fsql.CodeFirst.SyncStructure<SysAiChatSession>();
        fsql.CodeFirst.SyncStructure<SysAiChatTurn>();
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
    public async Task 写入反馈后可读回且只覆盖同一助手行()
    {
        var store = Store();
        var write = new AiTurnFeedbackWrite(AiFeedbackRatings.Good, [], null, Now.AddHours(-1));

        Assert.True(await store.SetTurnFeedbackAsync(1, "sess-a", 2, write));

        var turns = await store.GetTurnsAsync(1, "sess-a", null, 100);
        var assistant = turns.Turns.Single(turn => turn.Seq == 2);
        Assert.NotNull(assistant.Feedback);
        Assert.Equal(AiFeedbackRatings.Good, assistant.Feedback!.Rating);
        Assert.Null(turns.Turns.Single(turn => turn.Seq == 1).Feedback);
    }

    [Fact]
    public async Task 越权与他人的会话按不存在处理()
    {
        var store = Store();

        // 用户 2 不是 sess-a 的归属人：与「会话不存在」同语义
        Assert.False(await store.SetTurnFeedbackAsync(2, "sess-a", 2,
            new AiTurnFeedbackWrite(AiFeedbackRatings.Bad, [], null, Now)));
        // 用户行不可反馈
        Assert.False(await store.SetTurnFeedbackAsync(1, "sess-a", 1,
            new AiTurnFeedbackWrite(AiFeedbackRatings.Bad, [], null, Now)));
        Assert.False(await store.ClearTurnFeedbackAsync(2, "sess-a", 2));
        Assert.False(await store.ClearTurnFeedbackAsync(1, "sess-a", 9));
    }

    [Fact]
    public async Task 重复设置同一轮次只保留最新一条且清空幂等()
    {
        var store = Store();

        Assert.True(await store.SetTurnFeedbackAsync(1, "sess-a", 4,
            new AiTurnFeedbackWrite(AiFeedbackRatings.Bad, [AiFeedbackReasons.Other], "第一次", Now.AddHours(-5))));
        Assert.True(await store.SetTurnFeedbackAsync(1, "sess-a", 4,
            new AiTurnFeedbackWrite(AiFeedbackRatings.Good, [], null, Now.AddHours(-2))));

        var first = (await store.GetTurnsAsync(1, "sess-a", null, 100)).Turns.Single(turn => turn.Seq == 4);
        Assert.Equal(AiFeedbackRatings.Good, first.Feedback!.Rating);
        Assert.Empty(first.Feedback.ReasonTags);
        Assert.Null(first.Feedback.Comment);

        // 清空两次都成功：第二次该助手行仍在，只是没有反馈可清
        Assert.True(await store.ClearTurnFeedbackAsync(1, "sess-a", 4));
        Assert.True(await store.ClearTurnFeedbackAsync(1, "sess-a", 4));
        var cleared = (await store.GetTurnsAsync(1, "sess-a", null, 100)).Turns.Single(turn => turn.Seq == 4);
        Assert.Null(cleared.Feedback);
    }

    [Fact]
    public async Task 总览只数窗口内助手行并给出比率()
    {
        var overview = await OverviewAsync(7);

        Assert.Equal(7, overview.Days);
        Assert.Equal(3, overview.TotalAssistantTurns);
        Assert.Equal(3, overview.RatedCount);
        Assert.Equal(1, overview.GoodCount);
        Assert.Equal(2, overview.BadCount);
        Assert.Equal(Math.Round(1 / 3d, 4), overview.LikeRate);
        Assert.Equal(1, overview.FeedbackRate);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(500, 90)]
    public async Task 总览天数按一到九十天夹取(int days, int expected)
    {
        var overview = await OverviewAsync(days);

        Assert.Equal(expected, overview.Days);
    }

    [Fact]
    public async Task 明细默认按反馈时间倒序并回填模型与智能体名()
    {
        var page = await ListAsync(new GetAiFeedbackListQuery());

        Assert.Equal(3, page.Total);
        Assert.Equal([2, 4, 2], page.Rows.Select(row => row.Seq).ToArray());
        Assert.Equal(["sess-a", "sess-a", "sess-b"], page.Rows.Select(row => row.SessionId).ToArray());

        var latest = page.Rows.ElementAt(0);
        Assert.Equal("m1", latest.ModelKey);
        Assert.Equal("主力模型", latest.ModelName);
        Assert.Equal("100", latest.AgentId);
        Assert.Equal("测试智能体", latest.AgentName);
        Assert.Equal(2, latest.CitationCount);
        Assert.Equal(AiFeedbackRatings.Good, latest.Rating);
        Assert.Equal(Now.AddHours(-1), DateUtils.EnsureUtc(latest.FeedbackTime!.Value));

        var degraded = page.Rows.ElementAt(1);
        Assert.Equal("m2", degraded.ModelKey);
        Assert.Equal("备用模型", degraded.ModelName);
        Assert.Equal("m1", degraded.DegradedFrom);

        // 无智能体会话：ID 与名称均为空，不留残余
        Assert.Null(page.Rows.ElementAt(2).AgentId);
        Assert.Null(page.Rows.ElementAt(2).AgentName);
    }

    [Fact]
    public async Task 明细摘要超长截断并保留引用数与标签()
    {
        var page = await ListAsync(new GetAiFeedbackListQuery());

        Assert.Equal(3, page.Total);

        // 长正文（seq 2，好评，带两条引用）：摘要按 200 字截断补省略号，引用数保留
        var longContent = page.Rows.Single(row => row.SessionId == "sess-a" && row.Seq == 2);
        Assert.Equal(201, longContent.ContentSnippet.Length);
        Assert.EndsWith("…", longContent.ContentSnippet);
        Assert.Equal(2, longContent.CitationCount);

        // 差评行（seq 4，无引用）：原因标签与备注完整回读
        var badRow = page.Rows.Single(row => row.SessionId == "sess-a" && row.Seq == 4);
        Assert.Equal([AiFeedbackReasons.Incorrect, AiFeedbackReasons.Irrelevant],
            badRow.ReasonTags.ToArray());
        Assert.Equal("答非所问", badRow.Comment);
        Assert.Equal(0, badRow.CitationCount);
    }

    [Fact]
    public async Task 明细按原因标签过滤不会因子串误伤()
    {
        // other 不应命中 outdated；JSON 元素带引号匹配
        var byOther = await ListAsync(new GetAiFeedbackListQuery(ReasonTag: AiFeedbackReasons.Other));
        Assert.Empty(byOther.Rows);

        var byOutdated = await ListAsync(new GetAiFeedbackListQuery(ReasonTag: AiFeedbackReasons.Outdated));
        Assert.Single(byOutdated.Rows);
        Assert.Equal("sess-b", byOutdated.Rows.ElementAt(0).SessionId);
    }

    [Fact]
    public async Task 明细按模型与智能体过滤()
    {
        var byModel = await ListAsync(new GetAiFeedbackListQuery(ModelKey: "m2"));
        Assert.Single(byModel.Rows);
        Assert.Equal(4, byModel.Rows.ElementAt(0).Seq);

        var byAgent = await ListAsync(new GetAiFeedbackListQuery(AgentId: 100));
        Assert.Equal(2, byAgent.Total);
        Assert.All(byAgent.Rows, row => Assert.Equal("100", row.AgentId));

        var noAgent = await ListAsync(new GetAiFeedbackListQuery(AgentId: 999));
        Assert.Empty(noAgent.Rows);
    }

    [Fact]
    public async Task 明细分页与非法筛选兜底()
    {
        var first = await ListAsync(new GetAiFeedbackListQuery(PageNum: 1, PageSize: 2));
        Assert.Equal(3, first.Total);
        Assert.Equal(2, first.Rows.Count);

        var second = await ListAsync(new GetAiFeedbackListQuery(PageNum: 2, PageSize: 2));
        Assert.Single(second.Rows);
        Assert.Equal(2, second.Rows.ElementAt(0).Seq);

        // 非法评级/原因码按「不过滤」处理，不报错打断列表
        var fallback = await ListAsync(new GetAiFeedbackListQuery(Rating: "neutral", ReasonTag: "wrong_tag"));
        Assert.Equal(3, fallback.Total);
    }

    private IAiChatSessionStore Store()
        => _provider!.GetRequiredService<IAiChatSessionStore>();

    private async Task<AiFeedbackOverview> OverviewAsync(int days)
    {
        var handler = new GetAiFeedbackOverviewQueryHandler(
            _provider!.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey),
            new FakeTimeProvider(Now),
            Options.Create(new DisplayOptions { TimeZone = "UTC" }));
        return await handler.Handle(new GetAiFeedbackOverviewQuery(days), CancellationToken.None);
    }

    private async Task<PageResult<AiFeedbackRecordItem>> ListAsync(GetAiFeedbackListQuery query)
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiModelDescriptor>>
            ([
                new(1, "m1", "主力模型", null, "https://example.com", "m1", null, 60, 20, null, false, true),
                new(2, "m2", "备用模型", null, "https://example.com", "m2", null, 60, 20, null, false, false)
            ]));

        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.ListPublishedByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiPublishedAgent>>
            ([
                new AiPublishedAgent(100, 200, "agent-x", "测试智能体", null, 1, "hash", null!, [])
            ]));

        var handler = new GetAiFeedbackListQueryHandler(
            _provider!.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey),
            new FakeTimeProvider(Now),
            Options.Create(new DisplayOptions { TimeZone = "UTC" }),
            registry,
            reader);
        return await handler.Handle(query, CancellationToken.None);
    }

    private static void Seed(IFreeSql fsql)
    {
        fsql.Insert(Session(101, 1, "sess-a", "m1", 100)).ExecuteAffrows();
        fsql.Insert(Session(102, 2, "sess-b", "m1", null)).ExecuteAffrows();
        // 窗口外的历史会话：用于验证总览只统计展示时区当前窗口
        fsql.Insert(Session(103, 3, "sess-c", "m1", null, createdAt: new DateTime(2026, 1, 1, 0, 0, 0,
            DateTimeKind.Utc))).ExecuteAffrows();

        // 会话 A：两轮
        fsql.Insert(Turn(1, 101, 1, SysAiChatTurn.RoleUser, "问题一", null, null, Now.AddHours(-2.5))).ExecuteAffrows();
        fsql.Insert(Turn(2, 101, 2, SysAiChatTurn.RoleAssistant, new string('答', 250), "m1", null,
            Now.AddHours(-2.5), citations: Citations())).ExecuteAffrows();
        fsql.Update<SysAiChatTurn>()
            .Where(a => a.Id == 2)
            .Set(a => a.FeedbackRating, AiFeedbackRatings.Good)
            .Set(a => a.FeedbackTime, Now.AddHours(-1))
            .ExecuteAffrows();
        fsql.Insert(Turn(3, 101, 3, SysAiChatTurn.RoleUser, "问题二", null, null, Now.AddHours(-2.2))).ExecuteAffrows();
        fsql.Insert(Turn(4, 101, 4, SysAiChatTurn.RoleAssistant, "回答二", "m2", "m1",
            Now.AddHours(-2.2))).ExecuteAffrows();
        fsql.Update<SysAiChatTurn>()
            .Where(a => a.Id == 4)
            .Set(a => a.FeedbackRating, AiFeedbackRatings.Bad)
            .Set(a => a.FeedbackReasonTagsJson, AiFeedbackReasonTagsJson.Serialize(
                [AiFeedbackReasons.Incorrect, AiFeedbackReasons.Irrelevant]))
            .Set(a => a.FeedbackComment, "答非所问")
            .Set(a => a.FeedbackTime, Now.AddHours(-2))
            .ExecuteAffrows();

        // 会话 B：一轮，仅点踩
        fsql.Insert(Turn(5, 102, 1, SysAiChatTurn.RoleUser, "问题三", null, null, Now.AddHours(-3.2))).ExecuteAffrows();
        fsql.Insert(Turn(6, 102, 2, SysAiChatTurn.RoleAssistant, "回答三", "m1", null,
            Now.AddHours(-3.2))).ExecuteAffrows();
        fsql.Update<SysAiChatTurn>()
            .Where(a => a.Id == 6)
            .Set(a => a.FeedbackRating, AiFeedbackRatings.Bad)
            .Set(a => a.FeedbackReasonTagsJson, AiFeedbackReasonTagsJson.Serialize([AiFeedbackReasons.Outdated]))
            .Set(a => a.FeedbackTime, Now.AddHours(-3))
            .ExecuteAffrows();

        // 窗口外：不计入任何统计
        fsql.Insert(Turn(7, 103, 1, SysAiChatTurn.RoleUser, "旧问题", null, null,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))).ExecuteAffrows();
        fsql.Insert(Turn(8, 103, 2, SysAiChatTurn.RoleAssistant, "旧回答", "m1", null,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))).ExecuteAffrows();
    }

    private static SysAiChatSession Session(long id, long userId, string sessionId, string modelKey, long? agentId,
        DateTime? createdAt = null)
        => new()
        {
            Id = id,
            UserId = userId,
            SessionId = sessionId,
            ModelKey = modelKey,
            AgentId = agentId,
            Title = sessionId,
            TurnCount = 2,
            LastMessageAt = createdAt ?? Now.AddHours(-1),
            CreateTime = createdAt
        };

    private static SysAiChatTurn Turn(long id, long sessionPk, int seq, string role, string content,
        string? modelKey, string? degradedFrom, DateTime createdAt, string? citations = null)
        => new()
        {
            Id = id,
            SessionPk = sessionPk,
            Seq = seq,
            ContextGeneration = 0,
            Role = role,
            Content = content,
            ModelKey = modelKey,
            DegradedFrom = degradedFrom,
            InputTokens = 1,
            OutputTokens = 1,
            DurationMs = 10,
            CitationsJson = citations,
            CreateTime = createdAt
        };

    private static string Citations()
        => AiCitationJson.Serialize(
        [
            Citation(1, "知识库A"), Citation(2, "知识库B")
        ])!;

    private static AiChatCitation Citation(long knowledgeId, string name)
        => new(knowledgeId, name, 1, $"{name}.txt", knowledgeId * 10, 1, "片段", 0.9);
}
