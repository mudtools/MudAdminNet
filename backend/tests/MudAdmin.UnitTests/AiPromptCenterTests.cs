using System.Globalization;

using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Ai.Governance;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests;

/// <summary>槽位模板的变量契约（docs/需求说明-05-AI.md §5.1.4）。</summary>
public sealed class PromptTemplateTests
{
    [Fact]
    public void 变量解析应去重且保留首次出现顺序()
    {
        var variables = PromptTemplate.ParseVariables("{{b}} 与 {{ a }} 还有 {{b}}");

        Assert.Equal(["b", "a"], variables);
    }

    [Fact]
    public void 渲染应替换已知变量并原样保留未知变量()
    {
        var rendered = PromptTemplate.Render("生成 {{maxQuestions}} 条，上限 {{maxChars}}，未知 {{xxx}}",
            new Dictionary<string, string> { ["maxQuestions"] = "3", ["maxChars"] = "30" });

        Assert.Equal("生成 3 条，上限 30，未知 {{xxx}}", rendered);
    }

    [Fact]
    public void 槽位校验应拒绝白名单之外的变量()
    {
        var slot = AiPromptSlots.Find(AiPromptSlots.FollowUp)!;

        Assert.Null(PromptTemplate.ValidateSlotVariables(slot, "生成 {{maxQuestions}} 条"));
        var error = PromptTemplate.ValidateSlotVariables(slot, "生成 {{maxQuestions}} 条，{{bogus}}");
        Assert.NotNull(error);
        Assert.Contains("bogus", error);
    }

    [Fact]
    public void 不支持变量的槽位应拒绝任何变量()
    {
        var slot = AiPromptSlots.Find(AiPromptSlots.QueryCondense)!;

        Assert.NotNull(PromptTemplate.ValidateSlotVariables(slot, "使用 {{anything}} 改写"));
    }

    [Fact]
    public void 槽位内置正文应覆盖全部消费点且与常量一致()
    {
        // 4 个既有槽位 + PRD-23 新增：chat.work.plan / chat.work.ask / chat.memory.recall
        Assert.Equal(7, AiPromptSlots.All.Count);
        Assert.All(AiPromptSlots.All, slot => Assert.False(string.IsNullOrWhiteSpace(slot.BuiltInContent)));
        Assert.Contains(AiPromptSlots.All, slot => slot.Key == AiPromptSlots.WorkPlan);
        Assert.Contains(AiPromptSlots.All, slot => slot.Key == AiPromptSlots.WorkAsk);
        Assert.Contains(AiPromptSlots.All, slot => slot.Key == AiPromptSlots.MemoryRecall);
        // 模式协议与记忆召回包装不接受变量：防止注入占位符绕过白名单
        Assert.All(
            AiPromptSlots.All.Where(slot => slot.Key is AiPromptSlots.WorkPlan or AiPromptSlots.WorkAsk
                or AiPromptSlots.MemoryRecall),
            slot => Assert.Empty(slot.Variables));
        // 摘要模板暴露建议字数变量，渲染后必须与改造前的固定文案逐字等价
        Assert.Equal(
            "你是对话摘要器。把用户提供的较早对话压缩为不超过 600 字的中文要点：保留用户的目标、已给出的结论与关键数据，"
            + "省略寒暄与重复内容。只输出摘要正文，不要任何前后缀。",
            PromptTemplate.Render(AiPromptSlots.BuiltIn(AiPromptSlots.ContextSummary),
                new Dictionary<string, string> { ["suggestChars"] = "600" }));
    }
}

/// <summary>系统默认提示词判定（docs/需求说明-05-AI.md §5.2.3）：槽位 + 内置助手，不支持删除。</summary>
public sealed class AiSystemPromptsTests
{
    [Fact]
    public void 槽位与内置助手提示词应判定为系统默认()
    {
        Assert.True(AiSystemPrompts.IsSystemPrompt(AiBuiltInAgent.SystemAssistantPromptKey));
        Assert.True(AiSystemPrompts.IsSystemPrompt(" system.assistant "));
        Assert.All(AiPromptSlots.All, slot => Assert.True(AiSystemPrompts.IsSystemPrompt(slot.Key)));
    }

    [Fact]
    public void 用户自建提示词不应判定为系统默认()
    {
        Assert.False(AiSystemPrompts.IsSystemPrompt("rag.answer"));
        Assert.False(AiSystemPrompts.IsSystemPrompt("chat.free"));
        Assert.False(AiSystemPrompts.IsSystemPrompt(null));
        Assert.False(AiSystemPrompts.IsSystemPrompt(""));
    }
}

/// <summary>槽位提供器：命中/缺失/异常/熔断/缓存（T1）。</summary>
public sealed class AiPromptSlotProviderTests
{
    private static AiPromptSlotProvider Build(ISysAiPromptRepository repository, bool enabled = true,
        FakeTimeProvider? time = null, AiPromptSlotCache? cache = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions
        {
            PromptSlots = new AiPromptSlotOptions { Enabled = enabled }
        });
        return new AiPromptSlotProvider(repository, cache ?? new AiPromptSlotCache(time ?? new FakeTimeProvider()),
            monitor, NullLogger<AiPromptSlotProvider>.Instance);
    }

    /// <summary>取内置正文（回退值）；<c>content == null</c> 表示资产不存在。</summary>
    private static ISysAiPromptRepository RepositoryWith(string? content)
    {
        var repository = Substitute.For<ISysAiPromptRepository>();
        if (content is null)
        {
            repository.GetByKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns((SysAiPrompt?)null);
            return repository;
        }

        // 领域层禁止空/空白正文，这里直接写属性模拟"脏数据已落库"的运行时防御场景
        var prompt = SysAiPrompt.Create(AiPromptSlots.QueryCondense, "改写", "占位正文", null);
        prompt.Content = content;
        repository.GetByKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(prompt);
        return repository;
    }

    [Fact]
    public async Task 命中槽位应返回资产正文()
    {
        var provider = Build(RepositoryWith("自定义改写指令"));

        Assert.Equal("自定义改写指令", await provider.ResolveAsync(AiPromptSlots.QueryCondense));
    }

    [Fact]
    public async Task 资产缺失或正文空白应返回空由调用方回退()
    {
        Assert.Null(await Build(RepositoryWith(null)).ResolveAsync(AiPromptSlots.QueryCondense));
        Assert.Null(await Build(RepositoryWith("   ")).ResolveAsync(AiPromptSlots.QueryCondense));
    }

    [Fact]
    public async Task 仓储异常不得冒泡()
    {
        var repository = Substitute.For<ISysAiPromptRepository>();
        repository.GetByKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<SysAiPrompt?>>(_ => throw new InvalidOperationException("db down"));

        Assert.Null(await Build(repository).ResolveAsync(AiPromptSlots.QueryCondense));
    }

    [Fact]
    public async Task 熔断开关关闭时应恒返回空且不读库()
    {
        var repository = RepositoryWith("自定义改写指令");

        Assert.Null(await Build(repository, enabled: false).ResolveAsync(AiPromptSlots.QueryCondense));
        await repository.DidNotReceiveWithAnyArgs().GetByKeyAsync(default!, default);
    }

    [Fact]
    public async Task 缓存应命中间隔内的重复解析且六十秒后失效()
    {
        var time = new FakeTimeProvider();
        var repository = RepositoryWith("自定义改写指令");
        var provider = Build(repository, time: time);

        await provider.ResolveAsync(AiPromptSlots.QueryCondense);
        await provider.ResolveAsync(AiPromptSlots.QueryCondense);
        await repository.Received(1).GetByKeyAsync(AiPromptSlots.QueryCondense, Arg.Any<CancellationToken>());

        time.Advance(TimeSpan.FromSeconds(61));
        await provider.ResolveAsync(AiPromptSlots.QueryCondense);
        await repository.Received(2).GetByKeyAsync(AiPromptSlots.QueryCondense, Arg.Any<CancellationToken>());
    }
}

/// <summary>
/// 提示词中心 SQLite 实库测试：引用读模型、删除拦截、版本历史与槽位保存校验（T6/T7/T9）。
/// </summary>
public sealed class AiPromptCenterRepositoryTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_prompt_center_{Guid.NewGuid():N}.db");
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-02-03T04:05:06Z", CultureInfo.InvariantCulture));
    private readonly FakeAgentKnowledgeStore _knowledge = new();
    private IFreeSql _fsql = null!;
    private long _nextId = 100;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        new AiAssetEntityMappings().Configure(_fsql);
        // 生产装配的审计 AOP：雪花主键回填（仓储层 Insert 后依赖 entity.Id 写子表）
        AuditAop.Register(_fsql, _time);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure(typeof(SysAiPrompt), typeof(SysAiPromptVersion),
            typeof(SysAiAgent), typeof(SysAiAgentVersion));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    private SysAiPromptRepository PromptRepository() => new(_fsql, _time);

    private SysAiPromptVersionRepository VersionRepository() => new(_fsql);

    private SysAiAgentRepository AgentRepository() => new(_fsql, _knowledge, _time);

    private AiPromptReferenceReader ReferenceReader()
        => new(_fsql, NullLogger<AiPromptReferenceReader>.Instance);

    private async Task<SysAiPrompt> InsertPromptAsync(string content = "初始正文", string key = "system.assistant")
    {
        var prompt = SysAiPrompt.Create(key, "提示词", content, null);
        prompt.Id = _nextId++;
        await PromptRepository().AddAsync(prompt);
        return prompt;
    }

    /// <summary>插入一个引用 <paramref name="promptKey"/> v<paramref name="pinnedVersion"/> 的智能体版本。</summary>
    private async Task<long> InsertAgentVersionAsync(string agentKey, string promptKey, int? pinnedVersion,
        string status, string? rawJson = null)
    {
        var agents = AgentRepository();
        var agent = await agents.GetByKeyAsync(agentKey)
                    ?? SysAiAgent.Create(agentKey, agentKey, null, null);
        if (agent.Id == 0)
        {
            agent.Id = _nextId++;
            await agents.AddAsync(agent);
        }

        var config = new AiAgentDraftConfig("single", "chat-main",
            new AiAgentPromptReference(promptKey, pinnedVersion),
            new AiAgentModelParameters(),
            new AiAgentKnowledgeConfig(false),
            new AiAgentSkillsConfig(),
            new AiAgentOrchestrationConfig(),
            new AiAgentBasicConfig());
        var (json, hash) = AiAgentConfigCodecAccess.SerializeDraft(config);
        var versionNo = await agents.GetNextVersionNoAsync(agent.Id);
        var version = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, rawJson ?? json,
            AiAgentConfigJson.ComputeHash(rawJson ?? json));
        version.Id = _nextId++;
        await agents.AddVersionAsync(version);
        if (status != SysAiAgentVersion.Draft)
        {
            await _fsql.Update<SysAiAgentVersion>()
                .Set(v => v.Status, status)
                .Where(v => v.Id == version.Id)
                .ExecuteAffrowsAsync();
        }

        return version.Id;
    }

    [Fact]
    public async Task 引用汇总应区分草稿已发布并识别锁定旧版本()
    {
        await InsertPromptAsync();
        await InsertAgentVersionAsync("draft-agent", "system.assistant", 1, SysAiAgentVersion.Draft);
        await InsertAgentVersionAsync("published-agent", "system.assistant", 1, SysAiAgentVersion.Published);

        var summary = (await ReferenceReader().GetSummariesAsync(["system.assistant"]))["system.assistant"];
        Assert.Equal(1, summary.Draft);
        Assert.Equal(1, summary.Published);
        Assert.Equal(0, summary.DraftPinnedStale);

        // 改版后：锁定 v1 的草稿必然发布冲突
        var prompt = await PromptRepository().GetByKeyAsync("system.assistant");
        prompt!.UpdateDetails(prompt.Name, "改版正文", null);
        Assert.True(await PromptRepository().UpdateAsync(prompt));

        var stale = (await ReferenceReader().GetSummariesAsync(["system.assistant"]))["system.assistant"];
        Assert.Equal(1, stale.DraftPinnedStale);
    }

    [Fact]
    public async Task 畸形配置应跳过且不影响其它引用统计()
    {
        await InsertPromptAsync();
        await InsertAgentVersionAsync("broken-agent", "system.assistant", 1, SysAiAgentVersion.Draft,
            rawJson: "{not-json");
        await InsertAgentVersionAsync("good-agent", "system.assistant", 1, SysAiAgentVersion.Published);

        var summary = (await ReferenceReader().GetSummariesAsync(["system.assistant"]))["system.assistant"];

        Assert.Equal(0, summary.Draft);
        Assert.Equal(1, summary.Published);
        Assert.Empty(await ReferenceReader().GetSummariesAsync([]));
    }

    [Fact]
    public async Task 引用明细应带作用域与锁定版本()
    {
        await InsertPromptAsync();
        await InsertAgentVersionAsync("draft-agent", "system.assistant", 1, SysAiAgentVersion.Draft);
        await InsertAgentVersionAsync("published-agent", "system.assistant", 1, SysAiAgentVersion.Archived);

        var items = await ReferenceReader().GetReferencesAsync("system.assistant");

        Assert.Equal(2, items.Count);
        Assert.Equal(AiPromptReferenceScopes.Draft, items[0].Scope);
        Assert.Equal(1, items[0].PinnedVersion);
        Assert.Equal(AiPromptReferenceScopes.Archived, items[1].Scope);
    }

    [Fact]
    public async Task 有草稿引用时删除应被拦截并给出智能体名()
    {
        var prompt = await InsertPromptAsync("自由正文", "chat.used");
        await InsertAgentVersionAsync("draft-agent", "chat.used", 1, SysAiAgentVersion.Draft);
        var handler = new DeleteSysAiPromptCommandHandler(PromptRepository(), ReferenceReader());

        var ex = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteSysAiPromptCommand([prompt.Id], [prompt.Version ?? 1]), CancellationToken.None)
                .AsTask());

        Assert.Contains("draft-agent", ex.Message);
        Assert.NotNull(await PromptRepository().GetAsync(prompt.Id));
    }

    [Fact]
    public async Task 仅已发布快照引用时应允许删除()
    {
        var prompt = await InsertPromptAsync("自由正文", "chat.free");
        await InsertAgentVersionAsync("published-agent", "chat.free", 1, SysAiAgentVersion.Published);
        var handler = new DeleteSysAiPromptCommandHandler(PromptRepository(), ReferenceReader());

        await handler.Handle(new DeleteSysAiPromptCommand([prompt.Id], [prompt.Version ?? 1]), CancellationToken.None);

        Assert.Null(await PromptRepository().GetAsync(prompt.Id));
    }

    [Fact]
    public async Task 批量删除应先整批校验避免删一半()
    {
        var free = await InsertPromptAsync("自由正文", "chat.free");
        var referenced = await InsertPromptAsync("被引用", "chat.used");
        await InsertAgentVersionAsync("draft-agent", "chat.used", 1, SysAiAgentVersion.Draft);
        var handler = new DeleteSysAiPromptCommandHandler(PromptRepository(), ReferenceReader());

        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new DeleteSysAiPromptCommand([free.Id, referenced.Id], [free.Version ?? 1, referenced.Version ?? 1]),
            CancellationToken.None).AsTask());

        Assert.NotNull(await PromptRepository().GetAsync(free.Id));
        Assert.NotNull(await PromptRepository().GetAsync(referenced.Id));
    }

    [Fact]
    public async Task 系统默认提示词应禁止删除()
    {
        // 内置助手提示词与平台槽位都由种子固定 ID 声明：删除留下墓碑会与重启补种冲突、且同名 key 无法重建
        var handler = new DeleteSysAiPromptCommandHandler(PromptRepository(), ReferenceReader());
        var assistant = await InsertPromptAsync("内置助手正文", AiBuiltInAgent.SystemAssistantPromptKey);
        var slot = await InsertPromptAsync("槽位正文", AiPromptSlots.QueryCondense);

        var ex = await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new DeleteSysAiPromptCommand([assistant.Id, slot.Id], [assistant.Version ?? 1, slot.Version ?? 1]),
            CancellationToken.None).AsTask());

        Assert.Contains("不支持删除", ex.Message);
        Assert.NotNull(await PromptRepository().GetAsync(assistant.Id));
        Assert.NotNull(await PromptRepository().GetAsync(slot.Id));
    }

    [Fact]
    public async Task 修改应写入历史且首次改版补齐旧版本()
    {
        var prompt = await InsertPromptAsync("第一版正文");
        var handler = new UpdateSysAiPromptCommandHandler(PromptRepository(), VersionRepository());

        await handler.Handle(new UpdateSysAiPromptCommand(new SysAiPromptBo
        {
            Id = prompt.Id,
            Name = "提示词",
            Content = "第二版正文",
            Version = 1
        }), CancellationToken.None);

        var versions = await VersionRepository().ListAsync(prompt.Id);
        Assert.Equal([2, 1], versions.Select(version => version.Version).ToArray());
        Assert.Equal("第一版正文", versions.Single(version => version.Version == 1).Content);
        Assert.Equal("第二版正文", versions.Single(version => version.Version == 2).Content);

        // 后续改版不再重复写旧版本
        var current = await PromptRepository().GetAsync(prompt.Id);
        await handler.Handle(new UpdateSysAiPromptCommand(new SysAiPromptBo
        {
            Id = prompt.Id,
            Name = "提示词",
            Content = "第三版正文",
            Version = current!.Version
        }), CancellationToken.None);

        var history = await VersionRepository().ListAsync(prompt.Id);
        int[] expectedVersions = [3, 2, 1];
        Assert.Equal(expectedVersions, history.Select(version => version.Version).ToArray());
    }

    [Fact]
    public async Task 回滚应把历史正文作为新版本提交且历史不删改()
    {
        var prompt = await InsertPromptAsync("第一版正文");
        var updateHandler = new UpdateSysAiPromptCommandHandler(PromptRepository(), VersionRepository());
        await updateHandler.Handle(new UpdateSysAiPromptCommand(new SysAiPromptBo
        {
            Id = prompt.Id,
            Name = "提示词",
            Content = "第二版正文",
            Version = 1
        }), CancellationToken.None);

        var current = await PromptRepository().GetAsync(prompt.Id);
        var rollbackHandler = new RollbackSysAiPromptCommandHandler(PromptRepository(), VersionRepository());
        await rollbackHandler.Handle(new RollbackSysAiPromptCommand(prompt.Id, 1, current!.Version),
            CancellationToken.None);

        var after = await PromptRepository().GetAsync(prompt.Id);
        Assert.Equal("第一版正文", after!.Content);
        Assert.Equal(3, after.Version);

        var history = await VersionRepository().ListAsync(prompt.Id);
        int[] expectedVersions = [3, 2, 1];
        Assert.Equal(expectedVersions, history.Select(version => version.Version).ToArray());
    }

    [Fact]
    public async Task 新增槽位提示词应校验变量白名单()
    {
        var handler = new AddSysAiPromptCommandHandler(PromptRepository(), VersionRepository());

        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(new AddSysAiPromptCommand(
            new SysAiPromptBo
            {
                PromptKey = AiPromptSlots.FollowUp,
                Name = "追问推荐",
                Content = "生成 {{unknown}} 条"
            }), CancellationToken.None).AsTask());

        var id = await handler.Handle(new AddSysAiPromptCommand(new SysAiPromptBo
        {
            PromptKey = AiPromptSlots.FollowUp,
            Name = "追问推荐",
            Content = "生成 {{maxQuestions}} 条"
        }), CancellationToken.None);

        var versions = await VersionRepository().ListAsync((long)id!);
        Assert.Equal(1, Assert.Single(versions).Version);
    }
}
