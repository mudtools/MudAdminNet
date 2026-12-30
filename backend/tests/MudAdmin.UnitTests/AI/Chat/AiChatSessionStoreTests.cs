using FreeSql;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// AI 会话存储测试（docs/需求说明-05-AI.md，Sqlite 临时库）：
/// 成对轮次写入、序号递增、标题生成、活跃窗口/模型变更重置、字符预算裁剪、
/// 回滚/删除语义、列表分页与轮次翻页。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AiChatSessionStoreTests : IDisposable
{
    private const long UserId = 7;
    private const string ModelKey = "gpt-test";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_session_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiChatSessionStore _store;

    public AiChatSessionStoreTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        // 与生产 FreeSqlConfigurator 同口径的全局逻辑删除过滤器，验证"越权/已删即不存在"
        _fsql.GlobalFilter.Apply<MudAdmin.SharedKernel.Domain.LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure<SysAiChatSession>();
        _fsql.CodeFirst.SyncStructure<SysAiChatTurn>();
        _fsql.CodeFirst.SyncStructure<SysAiChatCompaction>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);
        // 显式提供裁剪算法（无 token 计数器，token 口径退化为字符数，与生产未装配计数器时同口径）
        _store = new AiChatSessionStore(_fsql, new AiContextBudgetPlanner());
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    private static AiChatTurnWrite Write(string sessionId, string user, string assistant,
        DateTime? now = null, long userId = UserId, string modelKey = ModelKey,
        long? agentId = null, long? agentVersionId = null, string? citationsJson = null,
        string? reasoningContent = null)
        => new(userId, sessionId, modelKey, user, null, assistant, null, 10, 20, 123,
            now ?? DateTime.UtcNow, agentId, agentVersionId, citationsJson,
            ReasoningContent: reasoningContent);

    private Task<List<SysAiChatTurn>> TurnsAsync() => _fsql.Select<SysAiChatTurn>().OrderBy(a => a.Seq).ToListAsync();

    [Fact]
    public async Task 首次追加应创建会话并写入成对轮次()
    {
        await _store.AppendTurnAsync(Write("s1", "你好", "你好呀"));

        var session = await _fsql.Select<SysAiChatSession>().FirstAsync();
        Assert.NotNull(session);
        Assert.Equal(UserId, session!.UserId);
        Assert.Equal("你好", session.Title);
        Assert.Equal(1, session.TurnCount);
        Assert.Equal("0", session.DelFlag);

        var turns = await TurnsAsync();
        Assert.Equal(2, turns.Count);
        Assert.Equal((SysAiChatTurn.RoleUser, 1), (turns[0].Role, turns[0].Seq));
        Assert.Equal((SysAiChatTurn.RoleAssistant, 2), (turns[1].Role, turns[1].Seq));
        Assert.Equal("你好", turns[0].Content);
        Assert.Equal("你好呀", turns[1].Content);
        Assert.Equal(ModelKey, turns[1].ModelKey);
    }

    [Fact]
    public async Task 续聊应递增序号并累计轮次()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一"));
        await _store.AppendTurnAsync(Write("s1", "第二句", "回复二"));

        var session = await _fsql.Select<SysAiChatSession>().FirstAsync();
        Assert.Equal(2, session!.TurnCount);

        var turns = await TurnsAsync();
        Assert.Equal([1, 2, 3, 4], turns.Select(a => a.Seq).ToArray());
        Assert.Equal("第二句", turns[2].Content);
    }

    [Fact]
    public async Task 标题应压缩换行并截断三十字()
    {
        var longText = "第一行内容\n第二行内容" + new string('长', 40);

        await _store.AppendTurnAsync(Write("s1", longText, "回复"));

        var session = await _fsql.Select<SysAiChatSession>().FirstAsync();
        Assert.Equal(30, session!.Title.Length);
        Assert.DoesNotContain('\n', session.Title);
        Assert.StartsWith("第一行内容 第二行内容", session.Title);
    }

    [Fact]
    public async Task 空正文标题应回落为新会话()
    {
        await _store.AppendTurnAsync(Write("s1", "", "回复"));

        var session = await _fsql.Select<SysAiChatSession>().FirstAsync();
        Assert.Equal("新会话", session!.Title);
    }

    [Fact]
    public async Task 超过活跃窗口应返回重置且不带历史()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一", DateTime.UtcNow.AddHours(-2)));

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });

        Assert.NotNull(context);
        Assert.True(context!.ContextReset);
        Assert.Empty(context.Messages);
    }

    [Fact]
    public async Task 模型变更应返回重置且不带历史()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一"));

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", "another-model", null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });

        Assert.NotNull(context);
        Assert.True(context!.ContextReset);
        Assert.Empty(context.Messages);
    }

    [Fact]
    public async Task 智能体或发布版本变更应返回重置且不带历史()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一", agentId: 10, agentVersionId: 20));

        var changedAgent = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, 11, 20, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });
        var changedVersion = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, 10, 21, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });

        Assert.True(changedAgent!.ContextReset);
        Assert.True(changedVersion!.ContextReset);
        Assert.Empty(changedAgent.Messages);
        Assert.Empty(changedVersion.Messages);
    }

    [Fact]
    public async Task 子智能体链路会话不得出现在用户会话列表()
    {
        await _store.AppendTurnAsync(Write("s-parent", "父问题", "父回答"));
        await _store.AppendTurnAsync(new AiChatTurnWrite(UserId, "s-parent_agent_77", ModelKey,
            "子问题", null, "子回答", null, 1, 2, 10, DateTime.UtcNow, 77, 88, null,
            ScopeKind: AiChatScopeKinds.Agent, ScopeId: 77, ReasoningContent: null, IsSubAgentThread: true));

        var page = await _store.ListAsync(UserId, 1, 10);
        var item = Assert.Single(page.Rows);
        Assert.Equal("s-parent", item.SessionId);

        // 运行期上下文仍按 threadId 可查（子智能体多轮共享链路历史）
        var child = await _fsql.Select<SysAiChatSession>().Where(a => a.SessionId == "s-parent_agent_77").FirstAsync();
        Assert.NotNull(child);
        Assert.True(child!.IsSubAgentThread);
    }

    [Fact]
    public async Task 会话应持久化检索作用域并在列表返回()
    {
        await _store.AppendTurnAsync(new AiChatTurnWrite(UserId, "kb", ModelKey, "问题", null, "回答", null, 1, 2,
            10, DateTime.UtcNow, 100, 200, null, ScopeKind: "knowledge", ScopeId: 77));

        var session = await _fsql.Select<SysAiChatSession>().FirstAsync();
        Assert.Equal("knowledge", session!.ScopeKind);
        Assert.Equal(77, session.ScopeId);

        var item = Assert.Single((await _store.ListAsync(UserId, 1, 10)).Rows);
        Assert.Equal("knowledge", item.ScopeKind);
        Assert.Equal(77, item.ScopeId);
    }

    [Fact]
    public async Task 作用域变更应返回重置且不带历史()
    {
        await _store.AppendTurnAsync(new AiChatTurnWrite(UserId, "s1", ModelKey, "问题", null, "回答", null, 1, 2,
            10, DateTime.UtcNow, 100, 200, null, ScopeKind: "knowledge", ScopeId: 77));

        var sameScope = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, 100, 200, "knowledge", 77)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });
        var otherScope = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, 100, 200, "knowledge", 88)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });

        Assert.False(sameScope!.ContextReset);
        Assert.True(otherScope!.ContextReset);
        Assert.Empty(otherScope.Messages);
    }

    [Fact]
    public async Task 重置上下文后旧代际不应进入上下文和历史重放()
    {
        await _store.AppendTurnAsync(Write("s1", "旧智能体问题", "旧智能体回答", agentId: 10, agentVersionId: 20));
        var now = DateTime.UtcNow;
        await _store.ResetContextAsync(UserId, "s1", ModelKey, 11, 21, "agent", 0, now);
        await _store.AppendTurnAsync(Write("s1", "新智能体问题", "新智能体回答", now,
            agentId: 11, agentVersionId: 21));

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, 11, 21, "agent", 0)
        { NowUtc = now, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });
        var history = await _store.GetTurnsAsync(UserId, "s1", null, 10);

        Assert.False(context!.ContextReset);
        Assert.Equal(["新智能体问题", "新智能体回答"], context.Messages.Select(item => item.Content));
        Assert.Equal(["新智能体问题", "新智能体回答"], history.Turns.Select(item => item.Content));
        Assert.Equal([3, 4], history.Turns.Select(item => item.Seq));
    }

    [Fact]
    public async Task 窗口内应返回按时间正序的历史()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一"));
        await _store.AppendTurnAsync(Write("s1", "第二句", "回复二"));

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });

        Assert.NotNull(context);
        Assert.False(context!.ContextReset);
        Assert.Equal(["user", "assistant", "user", "assistant"], context.Messages.Select(m => m.Role).ToArray());
        Assert.Equal("第一句", context.Messages[0].Content);
    }

    [Fact]
    public async Task 字符预算应从最新往旧裁剪且历史首条为user()
    {
        await _store.AppendTurnAsync(Write("s1", "第一轮问题内容很长", "第一轮回答内容很长"));
        await _store.AppendTurnAsync(Write("s1", "第二轮问题", "第二轮回答"));

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 12 });
        Assert.NotNull(context);
        Assert.Equal(2, context!.Messages.Count);
        Assert.Equal(SysAiChatTurn.RoleUser, context.Messages[0].Role);
        Assert.Equal("第二轮问题", context.Messages[0].Content);
        Assert.Equal("第二轮回答", context.Messages[1].Content);
    }

    [Fact]
    public async Task 中间超大消息应整段裁剪且保留区连续()
    {
        // 第一轮很小、第一轮回答很长、第二轮很小：预算放不下长回答时，
        // 不能"跳过它继续保留更早的小问题"（否则历史出现 user,user,assistant 的空洞）。
        await _store.AppendTurnAsync(Write("s1", "你好", new string('长', 100)));
        await _store.AppendTurnAsync(Write("s1", "第二轮问题", "第二轮回答"));

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 30 });

        Assert.NotNull(context);
        Assert.Equal(["user", "assistant"], context!.Messages.Select(message => message.Role).ToArray());
        Assert.Equal("第二轮问题", context.Messages[0].Content);
        // 裁剪区覆盖前两条（seq 1、2），摘要序号必须能表达该区间
        Assert.Equal(2, context.DroppedThroughSeq);
        Assert.Equal(["你好", new string('长', 100)], context.Dropped!.Select(message => message.Content).ToArray());
    }

    // ── 上下文摘要压缩 ────────────────────────────────────

    [Fact]
    public async Task E5_超预算裁剪应返回裁剪区间与覆盖序号()
    {
        await _store.AppendTurnAsync(Write("s1", "第一轮问题内容很长", "第一轮回答内容很长"));
        await _store.AppendTurnAsync(Write("s1", "第二轮问题", "第二轮回答"));

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 12 });

        Assert.NotNull(context);
        // 裁剪区覆盖到保留区首条 seq - 1（保留区从第 3 条开始）
        Assert.Equal(2, context!.DroppedThroughSeq);
        Assert.NotNull(context.Dropped);
        Assert.Contains("第一轮问题内容很长", context.Dropped!.Select(m => m.Content));
        Assert.Null(context.CachedSummary);
    }

    [Fact]
    public async Task E5_无裁剪时不应返回摘要信息()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一"));

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 });

        Assert.NotNull(context);
        Assert.Null(context!.DroppedThroughSeq);
        Assert.Null(context.Dropped);
        Assert.Null(context.CachedSummary);
    }

    [Fact]
    public async Task E5_库内摘要已覆盖裁剪区间时应直接复用()
    {
        await _store.AppendTurnAsync(Write("s1", "第一轮问题内容很长", "第一轮回答内容很长"));
        await _store.AppendTurnAsync(Write("s1", "第二轮问题", "第二轮回答"));
        await _store.SaveContextSummaryAsync(UserId, "s1", "第一轮对话要点", 2);

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 12 });

        Assert.NotNull(context);
        Assert.Equal("第一轮对话要点", context!.CachedSummary);
        Assert.Equal(2, context.DroppedThroughSeq);
    }

    [Fact]
    public async Task E5_库内摘要未覆盖到裁剪区间时不应复用()
    {
        await _store.AppendTurnAsync(Write("s1", "第一轮问题内容很长", "第一轮回答内容很长"));
        await _store.AppendTurnAsync(Write("s1", "第二轮问题", "第二轮回答"));
        // 摘要只覆盖到 seq=1，本轮裁剪到 seq=2：不能复用
        await _store.SaveContextSummaryAsync(UserId, "s1", "过时摘要", 1);

        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s1", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 12 });

        Assert.NotNull(context);
        Assert.Null(context!.CachedSummary);
    }

    [Fact]
    public async Task E5_摘要保存应覆盖式更新()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一"));
        await _store.SaveContextSummaryAsync(UserId, "s1", "旧摘要", 1);
        await _store.SaveContextSummaryAsync(UserId, "s1", "新摘要", 1);

        var session = await _fsql.Select<SysAiChatSession>().FirstAsync();
        Assert.Equal("新摘要", session!.Summary);
        Assert.Equal(1, session.SummarySeq);
    }

    [Fact]
    public async Task 回滚应删除最后一轮并回退计数()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一"));
        await _store.AppendTurnAsync(Write("s1", "第二句", "回复二"));

        Assert.True(await _store.RollbackLastTurnAsync(UserId, "s1"));

        var session = await _fsql.Select<SysAiChatSession>().FirstAsync();
        Assert.Equal(1, session!.TurnCount);

        var turns = await TurnsAsync();
        Assert.Equal(["第一句", "回复一"], turns.Select(a => a.Content).ToArray());
    }

    [Fact]
    public async Task 回滚不存在的会话应返回false()
    {
        Assert.False(await _store.RollbackLastTurnAsync(UserId, "missing"));
    }

    [Fact]
    public async Task 删除会话应逻辑删会话并物理删轮次()
    {
        await _store.AppendTurnAsync(Write("s1", "第一句", "回复一"));

        Assert.True(await _store.DeleteAsync(UserId, "s1"));

        // 逻辑删除：默认过滤器下不再可见，但行仍在（保留审计痕迹）
        Assert.Equal(0, await _fsql.Select<SysAiChatSession>().CountAsync());
        Assert.Equal(1, await _fsql.Select<SysAiChatSession>().DisableGlobalFilter().CountAsync());
        // 轮次物理删除
        Assert.Equal(0, await _fsql.Select<SysAiChatTurn>().CountAsync());
    }

    [Fact]
    public async Task 删除与会话读写应按用户隔离()
    {
        await _store.AppendTurnAsync(Write("s1", "我的问题", "我的回答", userId: UserId));
        await _store.AppendTurnAsync(Write("s1", "他的问题", "他的回答", userId: UserId + 1));

        // 他人用同一 sessionId 读取/删除都不可见（越权与不存在同语义）；列表只返回自己的会话
        Assert.Null(await _store.FindContextAsync(new AiChatContextSpec(
            UserId + 1, "other", ModelKey, null, null, "agent", 0)
        { NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30), MaxTurns = 5, MaxChars = 4000 }));
        Assert.Equal("他的问题", Assert.Single((await _store.ListAsync(UserId + 1, 1, 10)).Rows).Title);
        Assert.False(await _store.DeleteAsync(UserId + 9, "s1"));

        Assert.True(await _store.DeleteAsync(UserId, "s1"));
        Assert.Equal(1, await _fsql.Select<SysAiChatSession>().CountAsync());
        Assert.Equal(2, await _fsql.Select<SysAiChatTurn>().CountAsync());
    }

    [Fact]
    public async Task 会话列表应按最后消息时间倒序分页()
    {
        var now = DateTime.UtcNow;
        await _store.AppendTurnAsync(Write("old", "旧会话", "回复", now.AddMinutes(-30)));
        await _store.AppendTurnAsync(Write("new", "新会话", "回复", now));
        await _store.AppendTurnAsync(Write("mid", "中间会话", "回复", now.AddMinutes(-10)));

        var page = await _store.ListAsync(UserId, 1, 2);

        Assert.Equal(3, page.Total);
        Assert.Equal(["new", "mid"], page.Rows.Select(a => a.SessionId).ToArray());
    }

    [Fact]
    public async Task 读取轮次应支持向前翻页()
    {
        for (var i = 1; i <= 3; i++)
        {
            await _store.AppendTurnAsync(Write("s1", $"问题{i}", $"回答{i}"));
        }

        var latest = await _store.GetTurnsAsync(UserId, "s1", null, 4);
        Assert.True(latest.HasMore);
        Assert.Equal([3, 4, 5, 6], latest.Turns.Select(a => a.Seq).ToArray());

        var earlier = await _store.GetTurnsAsync(UserId, "s1", 3, 4);
        Assert.False(earlier.HasMore);
        Assert.Equal([1, 2], earlier.Turns.Select(a => a.Seq).ToArray());
    }

    [Fact]
    public async Task 历史轮次应恢复知识引用元数据()
    {
        const string json = """[{"knowledgeId":1,"knowledgeName":"制度","documentId":2,"fileName":"a.txt","chunkId":3,"chunkNo":4,"snippet":"内容","score":0.8}]""";
        await _store.AppendTurnAsync(Write("s1", "问题", "回答", citationsJson: json));

        var turn = Assert.Single((await _store.GetTurnsAsync(UserId, "s1", null, 10)).Turns,
            item => item.Role == SysAiChatTurn.RoleAssistant);
        var citation = Assert.Single(turn.Citations!);
        Assert.Equal(1, citation.KnowledgeId);
        Assert.Equal(3, citation.ChunkId);
    }

    [Fact]
    public async Task 历史轮次应恢复思考内容()
    {
        await _store.AppendTurnAsync(Write("s1", "问题", "回答", reasoningContent: "先分析再作答"));

        var turns = (await _store.GetTurnsAsync(UserId, "s1", null, 10)).Turns;
        Assert.Null(turns.Single(item => item.Role == SysAiChatTurn.RoleUser).ReasoningContent);
        Assert.Equal("先分析再作答",
            turns.Single(item => item.Role == SysAiChatTurn.RoleAssistant).ReasoningContent);
    }

    [Fact]
    public async Task 读取不存在会话的轮次应返回空()
    {
        var result = await _store.GetTurnsAsync(UserId, "missing", null, 10);

        Assert.Empty(result.Turns);
        Assert.False(result.HasMore);
    }

    // 比例触发压缩与审计

    /// <summary>构造 N 轮等长历史，便于精确核算触发比与目标水位</summary>
    private async Task SeedEqualTurnsAsync(string sessionId, int turns, int contentLength)
    {
        var text = new string('内', contentLength);
        for (var i = 0; i < turns; i++)
        {
            await _store.AppendTurnAsync(Write(sessionId, $"{i}-{text}", text));
        }
    }

    [Fact]
    public async Task 达到触发比应按目标水位压缩并标记trigger()
    {
        await SeedEqualTurnsAsync("s-trigger", 2, 100);

        // 无 token 计数器时 token 口径退化为字符数；预算 400、触发比 0.5、目标比 0.5
        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s-trigger", ModelKey, null, null, "agent", 0)
        {
            NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30),
            MaxTurns = 10, MaxChars = 400, MaxTokens = 400,
            Compaction = new AiCompactionPolicy(MinKeptTurns: 0, TriggerRatio: 0.5, TargetRatio: 0.5)
        });

        Assert.NotNull(context);
        Assert.False(context!.ContextReset);
        Assert.Equal(AiCompactionSources.Trigger, context.CompactionSource);
        // 保留区回落到目标水位（200 字符 = 400 × 0.5），而不是满额 400
        Assert.True(context.Messages.Sum(message => message.Content.Length) <= 200);
        Assert.NotNull(context.DroppedThroughSeq);
    }

    [Fact]
    public async Task 未达触发比但字符预算不足应标记passive()
    {
        await SeedEqualTurnsAsync("s-passive", 2, 60);

        // 总历史 240 < 400×0.7=280：不触发主动压缩；字符预算 150 仍会裁剪
        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s-passive", ModelKey, null, null, "agent", 0)
        {
            NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30),
            MaxTurns = 10, MaxChars = 150, MaxTokens = 400,
            Compaction = new AiCompactionPolicy(MinKeptTurns: 1, TriggerRatio: 0.7, TargetRatio: 0.5)
        });

        Assert.NotNull(context);
        Assert.Equal(AiCompactionSources.Passive, context!.CompactionSource);
        Assert.NotNull(context.DroppedThroughSeq);
    }

    [Fact]
    public async Task 保底轮次内的最近历史不应被裁掉()
    {
        await SeedEqualTurnsAsync("s-minkeep", 2, 50);

        // 预算极小，但 MinKeptTurns=2（4 条消息）之内必须完整保留
        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s-minkeep", ModelKey, null, null, "agent", 0)
        {
            NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30),
            MaxTurns = 10, MaxChars = 1, MaxTokens = 1,
            Compaction = new AiCompactionPolicy(MinKeptTurns: 2, TriggerRatio: 0.7, TargetRatio: 0.5)
        });

        Assert.NotNull(context);
        Assert.Equal(4, context!.Messages.Count);
        Assert.Null(context.DroppedThroughSeq);
    }

    [Fact]
    public async Task 携带附件的消息不应因裁剪丢失()
    {
        const string attachments = """[{"kind":"text","ossId":1,"name":"证据.txt"}]""";
        await _store.AppendTurnAsync(new AiChatTurnWrite(UserId, "s-attach", ModelKey, "带附件的问题", attachments,
            "回答一", null, 1, 2, 10, DateTime.UtcNow));
        await _store.AppendTurnAsync(Write("s-attach", "第二轮问题", "第二轮回答"));

        // 预算只够最新一轮；附件轮次在正常裁剪边界之外，必须钉住保留
        var context = await _store.FindContextAsync(new AiChatContextSpec(
            UserId, "s-attach", ModelKey, null, null, "agent", 0)
        {
            NowUtc = DateTime.UtcNow, IdleWindow = TimeSpan.FromMinutes(30),
            MaxTurns = 10, MaxChars = 10, MaxTokens = 400,
            Compaction = new AiCompactionPolicy(MinKeptTurns: 1, TriggerRatio: 0.7, TargetRatio: 0.5)
        });

        Assert.NotNull(context);
        Assert.Equal(4, context!.Messages.Count);
        Assert.Contains(context.Messages, message => message.Role == SysAiChatTurn.RoleUser
                                                    && message.Content == "带附件的问题");
    }

    [Fact]
    public async Task 压缩审计应按会话隔离且幂等去重()
    {
        await _store.AppendTurnAsync(Write("s1", "问题", "回答"));
        await _store.AppendTurnAsync(Write("s2", "问题二", "回答二"));

        var trigger = new AiChatCompactionWrite(UserId, "s1", ModelKey, 10, 20, 2, "摘要", 1,
            AiCompactionSources.Trigger);
        await _store.AddCompactionAsync(trigger);
        // 同一 ThroughSeq 重试/并发不重复落库
        await _store.AddCompactionAsync(trigger with { Summary = "重复摘要" });

        // Passive 每会话只记最早一条
        await _store.AddCompactionAsync(trigger with { ThroughSeq = 5, Source = AiCompactionSources.Passive });
        await _store.AddCompactionAsync(trigger with { ThroughSeq = 9, Source = AiCompactionSources.Passive });

        var rows = await _fsql.Select<SysAiChatCompaction>().Where(a => a.SessionId == "s1").ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal([2L, 5L], rows.OrderBy(row => row.ThroughSeq).Select(row => row.ThroughSeq).ToArray());

        // 越权读取返回空；本人读取按时间正序
        Assert.Empty(await _store.ListCompactionsAsync(UserId + 1, "s1", 10));
        var items = await _store.ListCompactionsAsync(UserId, "s1", 10);
        Assert.Equal(2, items.Count);
        Assert.Equal(AiCompactionSources.Trigger, items[0].Source);
        Assert.Equal(AiCompactionSources.Passive, items[1].Source);
    }

    [Fact]
    public async Task 分类快照应随轮次写入并在重置上下文后清空()
    {
        const string snapshot = "[{\"key\":\"messages\",\"tokens\":120}]";
        await _store.AppendTurnAsync(Write("s1", "问题", "回答") with { ContextBreakdownJson = snapshot });

        var afterAppend = await _store.GetUsageSnapshotAsync(UserId, "s1", 10, 24_000);
        Assert.NotNull(afterAppend);
        Assert.Equal(snapshot, afterAppend!.ContextBreakdownJson);

        await _store.ResetContextAsync(UserId, "s1", ModelKey, null, null,
            AiChatScopeKinds.Agent, 0, DateTime.UtcNow);

        var afterReset = await _store.GetUsageSnapshotAsync(UserId, "s1", 10, 24_000);
        Assert.NotNull(afterReset);
        Assert.Null(afterReset!.ContextBreakdownJson);
    }
}
