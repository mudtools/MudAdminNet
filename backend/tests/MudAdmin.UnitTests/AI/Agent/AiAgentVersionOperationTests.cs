using System.Globalization;
using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Time.Testing;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

using MudAdmin.UnitTests.Testing.TestDoubles;
using MudAdmin.Domain.AI;
using MudAdmin.Application.AI.Ports;
namespace MudAdmin.UnitTests.AI.Agent;

public sealed class AiAgentVersionOperationTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_version_{Guid.NewGuid():N}.db");
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-02T03:04:05Z", CultureInfo.InvariantCulture));
    private readonly FakeAgentKnowledgeStore _knowledge = new();
    private AiAgentMcpStore _mcp = null!;
    private IFreeSql _fsql = null!;
    private long _nextId = 10_000;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}").Build();
        AuditAop.Register(_fsql, _time);
        new AiAssetEntityMappings().Configure(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", value => value.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure(typeof(SysAiPrompt), typeof(SysAiAgent), typeof(SysAiAgentVersion),
            typeof(AgentKnowledgeRef), typeof(SysAiAgentMcpRef), typeof(SysAiMcpServer), typeof(AgentSubAgentRef));
        var mcpServer = SysAiMcpServer.Create("mcp-docs", "https://example.com/mcp", null, null, null);
        mcpServer.Id = 9001;
        _fsql.Insert(mcpServer).ExecuteAffrowsAsync().GetAwaiter().GetResult();
        _mcp = new AiAgentMcpStore(_fsql, new SnowflakeIdGenerator());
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

    private async Task ReplaceMcpRefsAsync(long versionId)
    {
        using var uow = _fsql.CreateUnitOfWork();
        await new AiAgentMcpStore(uow.Orm, new SnowflakeIdGenerator())
            .ReplaceServerRefsAsync(versionId, [9001]);
        uow.Commit();
    }

    private SysAiPromptRepository Prompts(IFreeSql? orm = null) => new(orm ?? _fsql, _time);
    private SysAiAgentRepository Agents(IFreeSql? orm = null) => new(orm ?? _fsql, _knowledge, _time);

    private static IAiModelCatalog Models()
    {
        var catalog = Substitute.For<IAiModelCatalog>();
        catalog.FindAsync("chat-main", Arg.Any<CancellationToken>()).Returns(
            new AiModelCatalogItem(200, "chat-main", "主模型", AiModelTypes.Chat, true, true, 30, null));
        return catalog;
    }

    private static IAiKnowledgeCatalog Knowledge()
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        return catalog;
    }

    private static AiAgentPublishValidator Validator(ISysAiAgentRepository agents, ISysAiPromptRepository prompts,
        IAiModelCatalog models, IAiAgentMcpStore mcp, IAiKnowledgeCatalog? knowledge = null,
        IAiKnowledgeBindingAuthorizer? authorizer = null, IAiMcpServerDirectory? directory = null,
        IAiAgentSubAgentStore? subAgentStore = null)
        => new(
            new AiAgentPublishContextLoader(agents, subAgentStore ?? new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore()),
            [
                new PromptPublishRule(prompts),
                new ModelPublishRule(models),
                new KnowledgePublishRule(knowledge is null ? [] : [knowledge],
                    authorizer ?? Substitute.For<IAiKnowledgeBindingAuthorizer>()),
                new McpPublishRule(mcp, directory is null ? [] : [directory]),
                new SubAgentPublishRule(agents, subAgentStore ?? new NullAiAgentSubAgentStore()),
                new SkillPublishRule([], [], [], [])
            ]);

    private PublishSysAiAgentCommandHandler Publisher(ISysAiAgentRepository agents, ISysAiPromptRepository prompts,
        IAiMcpServerDirectory? directory = null, IAiModelCatalog? models = null,
        IAiKnowledgeCatalog? knowledge = null, IAiAgentSubAgentStore? subAgentStore = null)
        => new(agents, _time, Validator(agents, prompts, models ?? Models(), _mcp,
            knowledge ?? Knowledge(), Substitute.For<IAiKnowledgeBindingAuthorizer>(), directory, subAgentStore),
            new NullAiAgentSkillStore());

    private static AiAgentDraftConfig Config() => new(
        "single",
        "chat-main",
        new AiAgentPromptReference("system.assistant", 1),
        new AiAgentModelParameters(0.2, 0.9, 2_000),
        new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, [700, 701]),
        new AiAgentSkillsConfig(["search"], null),
        new AiAgentOrchestrationConfig(10, 12_000),
        new AiAgentBasicConfig("你好", ["能做什么？"], ["/help"], null, null));

    private async Task<(SysAiAgent Agent, SysAiPrompt Prompt, SysAiAgentVersion Published)> PublishAsync(
        string agentKey = "test-agent")
    {
        var prompts = Prompts();
        var agents = Agents();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "冻结正文", null);
        prompt.Id = ++_nextId;
        await prompts.AddAsync(prompt);
        var agent = SysAiAgent.Create(agentKey, "测试智能体", null, null);
        agent.Id = ++_nextId;
        await agents.AddAsync(agent);
        var config = Config();
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config with
        {
            Skills = new AiAgentSkillsConfig(["search"], null)
        });
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, 1, json, hash);
        draft.Id = ++_nextId;
        await agents.AddVersionAsync(draft);
        await agents.ReplaceKnowledgeRefsAsync(draft.Id, config.Knowledge!.Ids!);
        var publisher = Publisher(agents, prompts);
        await publisher.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, 1), CancellationToken.None);
        return ((await agents.GetAsync(agent.Id))!, (await prompts.GetAsync(prompt.Id))!,
            (await agents.GetVersionAsync(draft.Id))!);
    }

    [Fact]
    public async Task 运行时应从关系表回填MCP服务引用()
    {
        var prompts = Prompts();
        var agents = Agents();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "冻结正文", null);
        prompt.Id = ++_nextId;
        await prompts.AddAsync(prompt);
        var agent = SysAiAgent.Create("mcp-runtime", "MCP 运行时", null, null);
        agent.Id = ++_nextId;
        await agents.AddAsync(agent);
        var config = Config() with { Skills = new AiAgentSkillsConfig(["search"], ["9001"]) };
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config);
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, 1, json, hash);
        draft.Id = ++_nextId;
        await agents.AddVersionAsync(draft);
        await agents.ReplaceKnowledgeRefsAsync(draft.Id, config.Knowledge!.Ids!);
        await ReplaceMcpRefsAsync(draft.Id);
        var directory = Substitute.For<IAiMcpServerDirectory>();
        directory.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new AiMcpServerConnection(9001, "docs", "https://example.com/mcp",
                new Dictionary<string, string>(), 1)
        ]);
        await Publisher(agents, prompts, directory)
            .Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, 1), CancellationToken.None);

        var runtime = new AiAgentRuntimeReader(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql), new NullAiAgentSkillStore());
        var published = (await runtime.GetAsync(agent.Id))!;

        Assert.Null(published.Config.Skills.McpServerIds);
        Assert.Equal(["9001"], published.McpServerIds);
        Assert.Equal(["9001"], published.RuntimeSkills.McpServerIds);
        Assert.Equal(["search"], published.RuntimeSkills.ToolNames);
    }

    [Fact]
    public async Task 回滚应复制快照与知识引用并保留当前Published()
    {
        var (agent, _, source) = await PublishAsync();
        var agents = Agents();
        var handler = new RollbackSysAiAgentCommandHandler(agents, _mcp,
                Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore());

        var result = await handler.Handle(new RollbackSysAiAgentCommand(agent.Id, source.Id, agent.Version ?? 1),
            CancellationToken.None);
        var draft = await agents.GetVersionAsync(result.AgentVersionId);

        Assert.NotNull(draft);
        Assert.Equal(2, result.VersionNo);
        Assert.Equal(SysAiAgentVersion.Draft, draft.Status);
        // 回滚草稿剥离源快照冻结的提示词正文，哈希按草稿 JSON 重算
        Assert.Null(AiAgentConfigCodec.GetFrozenPrompt(draft.ConfigJson));
        Assert.Equal(AiAgentConfigJson.ComputeHash(draft.ConfigJson), draft.ConfigHash);
        Assert.Equal(draft.Version, result.DraftVersion);
        Assert.Equal([700, 701], await agents.GetKnowledgeIdsAsync(draft.Id));
        Assert.Equal(SysAiAgentVersion.Published, (await agents.GetVersionAsync(source.Id))!.Status);
        Assert.Equal(source.Id, (await agents.GetPublishedAsync(agent.Id))!.Id);
    }

    [Fact]
    public async Task 回滚应复制MCP服务引用()
    {
        var prompts = Prompts();
        var agents = Agents();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "冻结正文", null);
        prompt.Id = ++_nextId;
        await prompts.AddAsync(prompt);
        var agent = SysAiAgent.Create("mcp-rollback", "MCP 回滚", null, null);
        agent.Id = ++_nextId;
        await agents.AddAsync(agent);
        var config = Config() with
        {
            Skills = new AiAgentSkillsConfig(["search"], ["9001"])
        };
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config);
        var source = SysAiAgentVersion.CreateDraft(agent.Id, 1, json, hash);
        source.Id = ++_nextId;
        await agents.AddVersionAsync(source);
        await agents.ReplaceKnowledgeRefsAsync(source.Id, config.Knowledge!.Ids!);
        await ReplaceMcpRefsAsync(source.Id);
        var directory = Substitute.For<IAiMcpServerDirectory>();
        directory.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new AiMcpServerConnection(9001, "docs", "https://example.com/mcp",
                new Dictionary<string, string>(), 1)
        ]);
        await Publisher(agents, prompts, directory)
            .Handle(new PublishSysAiAgentCommand(agent.Id, source.Id, 1), CancellationToken.None);

        source = (await agents.GetVersionAsync(source.Id))!;
        var snapshot = AiAgentConfigJson.Deserialize<AiAgentSnapshot>(source.ConfigJson);
        Assert.Null(snapshot.Knowledge.Ids);
        Assert.Null(snapshot.Skills.McpServerIds);
        var runtime = new AiAgentRuntimeReader(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql), new NullAiAgentSkillStore());
        var published = await runtime.GetAsync(agent.Id);
        Assert.NotNull(published);
        Assert.Equal(["9001"], published.RuntimeSkills.McpServerIds);

        agent = (await agents.GetAsync(agent.Id))!;
        SysAiAgentDraftResult result;
        using (var uow = _fsql.CreateUnitOfWork())
        {
            result = await new RollbackSysAiAgentCommandHandler(
                    Agents(uow.Orm), new AiAgentMcpStore(uow.Orm, new SnowflakeIdGenerator()),
                    Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
                    new NullAiAgentSkillStore())
                .Handle(new RollbackSysAiAgentCommand(agent.Id, source.Id, agent.Version ?? 1),
                    CancellationToken.None);
            uow.Commit();
        }

        Assert.Equal([9001], await _mcp.GetServerIdsAsync(result.AgentVersionId));
    }

    private static AiAgentDraftConfig HierarchicalConfig(IReadOnlyList<long> subAgentIds)
        => Config() with
        {
            Mode = AiAgentModes.Hierarchical,
            Orchestration = new AiAgentOrchestrationConfig(10, 12_000, subAgentIds)
        };

    private async Task<SysAiAgent> CreateAgentAsync(string agentKey, string? visibleDomains = null)
    {
        var agent = SysAiAgent.Create(agentKey, $"{agentKey} 名称", null, null, visibleDomains: visibleDomains);
        agent.Id = ++_nextId;
        await Agents().AddAsync(agent);
        return agent;
    }

    private async Task<SysAiPrompt> CreatePromptAsync()
    {
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "冻结正文", null);
        prompt.Id = ++_nextId;
        await Prompts().AddAsync(prompt);
        return prompt;
    }

    private async Task<SysAiAgentVersion> AddDraftAsync(SysAiAgent agent, int versionNo, AiAgentDraftConfig config,
        IReadOnlyList<long>? subAgentIds = null)
    {
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config);
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, json, hash);
        draft.Id = ++_nextId;
        await Agents().AddVersionAsync(draft);
        if (subAgentIds is { Count: > 0 })
        {
            await new AiAgentSubAgentStore(_fsql).ReplaceRefsAsync(draft.Id, subAgentIds);
        }
        return draft;
    }

    [Fact]
    public async Task 发布必须拒绝绑定自身为子智能体()
    {
        var agent = await CreateAgentAsync("self-bind");
        await CreatePromptAsync();
        var draft = await AddDraftAsync(agent, 1, HierarchicalConfig([agent.Id]), [agent.Id]);
        var publisher = Publisher(Agents(), Prompts(), subAgentStore: new AiAgentSubAgentStore(_fsql));

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            publisher.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, 1), CancellationToken.None).AsTask());

        Assert.Contains("不能绑定自身", error.Message);
        Assert.Equal(SysAiAgentVersion.Draft, (await Agents().GetVersionAsync(draft.Id))!.Status);
    }

    [Fact]
    public async Task 发布必须拒绝未发布或适用端不覆盖的子智能体()
    {
        var child = await CreateAgentAsync("unpublished-child");
        var parent = await CreateAgentAsync("parent-of-unpublished", "admin,biz");
        await CreatePromptAsync();
        var draft = await AddDraftAsync(parent, 1, HierarchicalConfig([child.Id]), [child.Id]);
        var publisher = Publisher(Agents(), Prompts(), subAgentStore: new AiAgentSubAgentStore(_fsql));

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            publisher.Handle(new PublishSysAiAgentCommand(parent.Id, draft.Id, 1), CancellationToken.None).AsTask());

        Assert.Contains("尚未发布", error.Message);
    }

    [Fact]
    public async Task 发布必须沿已发布快照拒绝引用环()
    {
        // 先发布父（v1，无子智能体），再发布子并声明引用父；随后父的新草稿反向引用子即成环
        var parent = await CreateAgentAsync("cycle-parent");
        await CreatePromptAsync();
        var parentDraft = await AddDraftAsync(parent, 1, Config());
        await Publisher(Agents(), Prompts()).Handle(
            new PublishSysAiAgentCommand(parent.Id, parentDraft.Id, 1), CancellationToken.None);

        var child = await CreateAgentAsync("cycle-child");
        var childDraft = await AddDraftAsync(child, 1, HierarchicalConfig([parent.Id]), [parent.Id]);
        await Publisher(Agents(), Prompts(), subAgentStore: new AiAgentSubAgentStore(_fsql)).Handle(
            new PublishSysAiAgentCommand(child.Id, childDraft.Id, 1), CancellationToken.None);

        parent = (await Agents().GetAsync(parent.Id))!;
        var newDraft = await AddDraftAsync(parent, 2, HierarchicalConfig([child.Id]), [child.Id]);
        var publisher = Publisher(Agents(), Prompts(), subAgentStore: new AiAgentSubAgentStore(_fsql));

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            publisher.Handle(new PublishSysAiAgentCommand(parent.Id, newDraft.Id, 1), CancellationToken.None).AsTask());

        Assert.Contains("循环", error.Message);
        Assert.Contains($"#{parent.Id}", error.Message);
        Assert.Equal(SysAiAgentVersion.Draft, (await Agents().GetVersionAsync(newDraft.Id))!.Status);
    }

    [Fact]
    public async Task 草稿保存应持久化子智能体引用并在运行时回填()
    {
        var child = await CreateAgentAsync("persist-child");
        await CreatePromptAsync();
        var childDraft = await AddDraftAsync(child, 1, Config());
        await Publisher(Agents(), Prompts()).Handle(
            new PublishSysAiAgentCommand(child.Id, childDraft.Id, 1), CancellationToken.None);

        var parent = await CreateAgentAsync("persist-parent");
        var handler = new SysAiAgentDraftCommandHandler(Agents(), _mcp,
            Substitute.For<IAiKnowledgeBindingAuthorizer>(), new AiAgentSubAgentStore(_fsql),
            new NullAiAgentSkillStore());
        var saved = await handler.Handle(new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
        {
            AgentId = parent.Id,
            Version = parent.Version,
            Config = HierarchicalConfig([child.Id])
        }), CancellationToken.None);

        Assert.Equal([child.Id], await new AiAgentSubAgentStore(_fsql).GetSubAgentIdsAsync(saved.AgentVersionId));
        var publishDraft = (await Agents().GetVersionAsync(saved.AgentVersionId))!;
        await Publisher(Agents(), Prompts(), subAgentStore: new AiAgentSubAgentStore(_fsql)).Handle(
            new PublishSysAiAgentCommand(parent.Id, publishDraft.Id, publishDraft.Version ?? 1), CancellationToken.None);

        var runtime = new AiAgentRuntimeReader(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql), new NullAiAgentSkillStore());
        var published = await runtime.GetAsync(parent.Id);
        Assert.NotNull(published);
        Assert.Equal([child.Id], published.SubAgentIds);
    }

    [Fact]
    public async Task 发布体检应对多库未配重排给出非阻断警告()
    {
        var warning = await CheckAsync(new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, [700, 701]));
        var issue = Assert.Single(warning.Issues, item => item.Code == "knowledge_rerank_suggested");
        Assert.Equal(AiAgentPublishIssueLevels.Warning, issue.Level);
        Assert.Contains("重排", issue.Message);

        var configured = await CheckAsync(
            new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, [700, 701], "rerank-bge"));
        Assert.DoesNotContain(configured.Issues, item => item.Code == "knowledge_rerank_suggested");

        var single = await CheckAsync(new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, [700]));
        Assert.DoesNotContain(single.Issues, item => item.Code == "knowledge_rerank_suggested");

        var recallOff = await CheckAsync(new AiAgentKnowledgeConfig(false, 3, 0.4, null, false, [700, 701]));
        Assert.DoesNotContain(recallOff.Issues, item => item.Code == "knowledge_rerank_suggested");
    }

    private async Task<AiAgentPublishCheckResult> CheckAsync(AiAgentKnowledgeConfig knowledge)
    {
        var prompts = Prompts();
        var agents = Agents();
        var promptKey = $"check-prompt-{++_nextId}";
        var prompt = SysAiPrompt.Create(promptKey, "系统助手", "冻结正文", null);
        prompt.Id = ++_nextId;
        await prompts.AddAsync(prompt);
        var agent = SysAiAgent.Create($"check-{++_nextId}", "体检智能体", null, null);
        agent.Id = ++_nextId;
        await agents.AddAsync(agent);
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(Config() with
        {
            Prompt = new AiAgentPromptReference(promptKey, 1),
            Knowledge = knowledge
        });
        var version = SysAiAgentVersion.CreateDraft(agent.Id, 1, json, hash);
        version.Id = ++_nextId;
        await agents.AddVersionAsync(version);
        var ids = knowledge.Ids ?? [];
        await agents.ReplaceKnowledgeRefsAsync(version.Id, ids);
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>(
                ids.Select(id => new AiKnowledgeHealth(id, $"库{id}", true, true, true, 1024, 1, 1, 0, 0))
                    .ToArray()));
        var validator = Validator(agents, prompts, Models(), _mcp, catalog,
            Substitute.For<IAiKnowledgeBindingAuthorizer>());
        return (await validator.ValidateAsync(agent, version, CancellationToken.None)).Check;
    }

    [Fact]
    public async Task 发布应拒绝缺失停用或模块缺席的MCP服务()
    {
        var (agent, _, _) = await PublishAsync();
        var agents = Agents();
        var config = Config() with
        {
            Skills = new AiAgentSkillsConfig(["search"], ["9001"])
        };
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config);
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, 2, json, hash);
        draft.Id = ++_nextId;
        await agents.AddVersionAsync(draft);
        await agents.ReplaceKnowledgeRefsAsync(draft.Id, config.Knowledge!.Ids!);
        await ReplaceMcpRefsAsync(draft.Id);

        var missingModule = Publisher(agents, Prompts());
        var moduleError = await Assert.ThrowsAsync<ServiceException>(() =>
            missingModule.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, 1), CancellationToken.None).AsTask());
        Assert.Contains("MCP 服务模块未启用", moduleError.Message);

        var directory = Substitute.For<IAiMcpServerDirectory>();
        directory.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([]);
        var missingService = Publisher(agents, Prompts(), directory);
        var serviceError = await Assert.ThrowsAsync<ServiceException>(() =>
            missingService.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, 1), CancellationToken.None).AsTask());
        Assert.Contains("不存在或已停用", serviceError.Message);
        Assert.Equal(SysAiAgentVersion.Draft, (await agents.GetVersionAsync(draft.Id))!.Status);

        directory.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new AiMcpServerConnection(9001, "docs", "https://example.com/mcp",
                new Dictionary<string, string>(), 1)
        ]);
        var publisher = Publisher(agents, Prompts(), directory);
        await publisher.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, 1), CancellationToken.None);
        Assert.Equal(SysAiAgentVersion.Published, (await agents.GetVersionAsync(draft.Id))!.Status);
    }

    [Fact]
    public async Task 回滚父智能体CAS过期必须拒绝且不创建草稿()
    {
        var (agent, _, source) = await PublishAsync();
        var agents = Agents();
        var handler = new RollbackSysAiAgentCommandHandler(agents, _mcp,
                Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore());

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(new RollbackSysAiAgentCommand(agent.Id, source.Id, (agent.Version ?? 1) + 1),
                CancellationToken.None).AsTask());

        Assert.Null(await agents.GetDraftAsync(agent.Id));
        Assert.Equal(SysAiAgentVersion.Published, (await agents.GetVersionAsync(source.Id))!.Status);
    }

    [Fact]
    public async Task 回滚必须拒绝草稿源与跨智能体源()
    {
        var (agent, _, source) = await PublishAsync();
        var agents = Agents();
        var handler = new RollbackSysAiAgentCommandHandler(agents, _mcp,
                Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore());
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(Config());
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, 2, json, hash);
        draft.Id = ++_nextId;
        await agents.AddVersionAsync(draft);
        var other = SysAiAgent.Create("other-agent", "其他智能体", null, null);
        other.Id = ++_nextId;
        await agents.AddAsync(other);

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new RollbackSysAiAgentCommand(agent.Id, draft.Id, agent.Version ?? 1),
                CancellationToken.None).AsTask());
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new RollbackSysAiAgentCommand(other.Id, source.Id, other.Version ?? 1),
                CancellationToken.None).AsTask());

        Assert.Null(await agents.GetDraftAsync(other.Id));
    }

    [Fact]
    public async Task 已有草稿时回滚必须拒绝且不得覆盖草稿()
    {
        var (agent, _, source) = await PublishAsync();
        var agents = Agents();
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(Config());
        var existing = SysAiAgentVersion.CreateDraft(agent.Id, 2, json, hash);
        existing.Id = ++_nextId;
        await agents.AddVersionAsync(existing);
        var handler = new RollbackSysAiAgentCommandHandler(agents, _mcp,
                Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore());

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new RollbackSysAiAgentCommand(agent.Id, source.Id, agent.Version ?? 1), CancellationToken.None)
                .AsTask());

        Assert.Contains("已有草稿", error.Message);
        Assert.Equal(json, (await agents.GetVersionAsync(existing.Id))!.ConfigJson);
    }

    [Fact]
    public async Task 回滚草稿剥离冻结正文并按当前提示词重新解析发布()
    {
        var (agent, prompt, source) = await PublishAsync();
        var agents = Agents();
        var prompts = Prompts();
        var rollback = new RollbackSysAiAgentCommandHandler(agents, _mcp,
                Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore());
        var result = await rollback.Handle(new RollbackSysAiAgentCommand(agent.Id, source.Id, agent.Version ?? 1),
            CancellationToken.None);
        var draft = (await agents.GetVersionAsync(result.AgentVersionId))!;
        Assert.Null(AiAgentConfigCodec.GetFrozenPrompt(draft.ConfigJson));
        Assert.Equal(draft.Version, result.DraftVersion);

        prompt.UpdateDetails(prompt.Name, "最新正文", null);
        Assert.True(await prompts.UpdateAsync(prompt));

        // 提示词升版后，回滚草稿未改锁定版本时必须阻断而不是静默沿用旧正文
        var conflict = await Assert.ThrowsAsync<ServiceException>(() =>
            Publisher(agents, prompts).Handle(
                new PublishSysAiAgentCommand(agent.Id, draft.Id, draft.Version ?? 1), CancellationToken.None).AsTask());
        Assert.Contains("提示词", conflict.Message);
        Assert.Contains("已更新到 v2", conflict.Message);

        var saved = await new SysAiAgentDraftCommandHandler(agents, _mcp,
            Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore()).Handle(
            new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
            {
                AgentId = agent.Id,
                AgentVersionId = draft.Id,
                DraftVersion = draft.Version,
                Config = Config() with { Prompt = new AiAgentPromptReference("system.assistant", 2) }
            }), CancellationToken.None);
        var savedDraft = (await agents.GetVersionAsync(saved.AgentVersionId))!;
        Assert.Null(AiAgentConfigCodec.GetFrozenPrompt(savedDraft.ConfigJson));

        await Publisher(agents, prompts)
            .Handle(new PublishSysAiAgentCommand(agent.Id, savedDraft.Id, savedDraft.Version ?? 1),
                CancellationToken.None);
        var runtime = new AiAgentRuntimeReader(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql), new NullAiAgentSkillStore());
        var published = await runtime.GetAsync(agent.Id);
        Assert.NotNull(published);
        Assert.Equal("最新正文", published.Config.Prompt.Content);
        Assert.Equal(savedDraft.Id, published.AgentVersionId);
        Assert.Equal(SysAiAgentVersion.Archived, (await agents.GetVersionAsync(source.Id))!.Status);
    }

    [Fact]
    public async Task 回滚草稿修改无关参数后仍按当前提示词发布()
    {
        var (_, prompt, source) = await PublishAsync();
        var agents = Agents();
        var prompts = Prompts();
        var agent = (await agents.GetAsync(source.AgentId))!;
        var rollbackResult = await new RollbackSysAiAgentCommandHandler(agents, _mcp,
                Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore())
            .Handle(new RollbackSysAiAgentCommand(source.AgentId, source.Id, agent.Version ?? 1), CancellationToken.None);
        var draft = (await agents.GetVersionAsync(rollbackResult.AgentVersionId))!;
        Assert.Null(AiAgentConfigCodec.GetFrozenPrompt(draft.ConfigJson));
        var config = Config() with
        {
            Parameters = new AiAgentModelParameters(0.7, 0.9, 2_000)
        };

        var saved = await new SysAiAgentDraftCommandHandler(agents, _mcp,
            Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore()).Handle(
            new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
            {
                AgentId = agent.Id,
                AgentVersionId = draft.Id,
                DraftVersion = draft.Version,
                Config = config
            }), CancellationToken.None);
        var savedDraft = (await agents.GetVersionAsync(saved.AgentVersionId))!;

        Assert.Null(AiAgentConfigCodec.GetFrozenPrompt(savedDraft.ConfigJson));
        Assert.Equal(draft.Version + 1, saved.DraftVersion);
        await Publisher(agents, prompts)
            .Handle(new PublishSysAiAgentCommand(agent.Id, savedDraft.Id, savedDraft.Version ?? 1),
                CancellationToken.None);
        var runtime = new AiAgentRuntimeReader(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql), new NullAiAgentSkillStore());
        Assert.Equal("冻结正文", (await runtime.GetAsync(agent.Id))!.Config.Prompt.Content);
    }

    [Fact]
    public async Task 从已发布快照新建草稿后修改参数仍按当前提示词发布()
    {
        var (agent, prompt, _) = await PublishAsync();
        var agents = Agents();
        var prompts = Prompts();
        var config = Config() with
        {
            Parameters = new AiAgentModelParameters(0.6, 0.9, 2_000)
        };

        var saved = await new SysAiAgentDraftCommandHandler(agents, _mcp,
            Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore()).Handle(
            new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
            {
                AgentId = agent.Id,
                Config = config
            }), CancellationToken.None);
        var draft = (await agents.GetVersionAsync(saved.AgentVersionId))!;

        Assert.Null(AiAgentConfigCodec.GetFrozenPrompt(draft.ConfigJson));
        await Publisher(agents, prompts)
            .Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, draft.Version ?? 1), CancellationToken.None);
        var runtime = new AiAgentRuntimeReader(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql), new NullAiAgentSkillStore());
        Assert.Equal("冻结正文", (await runtime.GetAsync(agent.Id))!.Config.Prompt.Content);
    }

    [Fact]
    public async Task 回滚草稿发布仍应拒绝停用模型()
    {
        var (agent, _, source) = await PublishAsync();
        var agents = Agents();
        var result = await new RollbackSysAiAgentCommandHandler(agents, _mcp,
                Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore())
            .Handle(new RollbackSysAiAgentCommand(agent.Id, source.Id, agent.Version ?? 1), CancellationToken.None);
        var draft = (await agents.GetVersionAsync(result.AgentVersionId))!;
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("chat-main", Arg.Any<CancellationToken>()).Returns(
            new AiModelCatalogItem(200, "chat-main", "主模型", AiModelTypes.Chat, false, false, 30, null));
        var publisher = Publisher(agents, Prompts(), null, models);

        await Assert.ThrowsAsync<ServiceException>(() =>
            publisher.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, draft.Version ?? 1), CancellationToken.None)
                .AsTask());

        Assert.Equal(SysAiAgentVersion.Draft, (await agents.GetVersionAsync(draft.Id))!.Status);
    }

    [Fact]
    public async Task 新增草稿命令必须拒绝携带现有智能体或版本()
    {
        var handler = new SysAiAgentDraftCommandHandler(Agents(), _mcp,
            Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore());

        var withAgent = await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new CreateSysAiAgentDraftCommand(new SysAiAgentDraftBo
            {
                AgentId = 1,
                AgentKey = "new-agent",
                Name = "新智能体",
                Config = Config()
            }), CancellationToken.None).AsTask());
        var withVersion = await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new CreateSysAiAgentDraftCommand(new SysAiAgentDraftBo
            {
                AgentVersionId = 2,
                AgentKey = "new-agent",
                Name = "新智能体",
                Config = Config()
            }), CancellationToken.None).AsTask());

        Assert.Contains("不能指定", withAgent.Message);
        Assert.Contains("不能指定", withVersion.Message);
    }

    [Fact]
    public async Task 修改草稿必须指定智能体且不得清空缺省展示字段()
    {
        var (agent, _, _) = await PublishAsync();
        var agents = Agents();
        agent.UpdateDetails("保留名称", "保留说明", "1");
        Assert.True(await agents.UpdateAsync(agent));
        agent = (await agents.GetAsync(agent.Id))!;
        var handler = new SysAiAgentDraftCommandHandler(agents, _mcp,
            Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore());

        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo { Config = Config() }),
            CancellationToken.None).AsTask());
        await handler.Handle(new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
        {
            AgentId = agent.Id,
            Version = agent.Version,
            Config = Config()
        }), CancellationToken.None);

        var updated = (await agents.GetAsync(agent.Id))!;
        Assert.Equal("保留名称", updated.Name);
        Assert.Equal("保留说明", updated.Description);
        Assert.Equal("1", updated.Status);
    }

    [Fact]
    public async Task 修改草稿不触碰资产治理字段且保留资产现状()
    {
        var (agent, _, _) = await PublishAsync();
        var agents = Agents();
        agent.UpdateDetails("保留名称", "保留说明", "1");
        Assert.True(await agents.UpdateAsync(agent));
        agent = (await agents.GetAsync(agent.Id))!;
        var assetVersionBefore = agent.Version;
        var handler = new SysAiAgentDraftCommandHandler(agents, _mcp,
            Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore());

        await handler.Handle(new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
        {
            AgentId = agent.Id,
            Description = string.Empty,
            Status = "0",
            Config = Config()
        }), CancellationToken.None);

        var updated = (await agents.GetAsync(agent.Id))!;
        Assert.Equal("保留名称", updated.Name);
        Assert.Equal("保留说明", updated.Description);
        Assert.Equal("1", updated.Status);
        Assert.Equal(assetVersionBefore, updated.Version);
    }

    [Fact]
    public async Task 已存在草稿时缺少草稿版本标识必须拒绝避免弱化CAS()
    {
        var (agent, _, _) = await PublishAsync();
        var agents = Agents();
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(Config());
        var existing = SysAiAgentVersion.CreateDraft(agent.Id, 2, json, hash);
        existing.Id = ++_nextId;
        await agents.AddVersionAsync(existing);
        var handler = new SysAiAgentDraftCommandHandler(agents, _mcp,
            Substitute.For<IAiKnowledgeBindingAuthorizer>(), new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore());

        // 无 AgentVersionId 且已有草稿：拒绝，要求刷新
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => handler.Handle(
            new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo { AgentId = agent.Id, Config = Config() }),
            CancellationToken.None).AsTask());
        // 带 AgentVersionId 但缺 DraftVersion：拒绝，不走弱 CAS
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => handler.Handle(
            new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
            {
                AgentId = agent.Id,
                AgentVersionId = existing.Id,
                Config = Config()
            }), CancellationToken.None).AsTask());
        // 陈旧 DraftVersion：拒绝
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => handler.Handle(
            new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
            {
                AgentId = agent.Id,
                AgentVersionId = existing.Id,
                DraftVersion = (existing.Version ?? 1) + 1,
                Config = Config()
            }), CancellationToken.None).AsTask());

        var saved = await handler.Handle(new UpdateSysAiAgentDraftCommand(new SysAiAgentDraftBo
        {
            AgentId = agent.Id,
            AgentVersionId = existing.Id,
            DraftVersion = existing.Version,
            Config = Config() with { Parameters = new AiAgentModelParameters(0.8, 0.9, 2_000) }
        }), CancellationToken.None);
        Assert.Equal((existing.Version ?? 1) + 1, saved.DraftVersion);
    }

    [Fact]
    public async Task 发布必须显式校验提示词版本()
    {
        var (agent, _, _) = await PublishAsync();
        var agents = Agents();
        var config = Config() with { Prompt = new AiAgentPromptReference("system.assistant", 2) };
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config);
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, 2, json, hash);
        draft.Id = ++_nextId;
        await agents.AddVersionAsync(draft);
        await agents.ReplaceKnowledgeRefsAsync(draft.Id, config.Knowledge!.Ids!);
        var publisher = Publisher(agents, Prompts());

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            publisher.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, draft.Version ?? 1),
                CancellationToken.None).AsTask());

        Assert.IsNotType<ConcurrencyConflictException>(error);
        Assert.Contains("已更新到 v1", error.Message);
        Assert.Contains("v2", error.Message);
        Assert.Equal(SysAiAgentVersion.Draft, (await agents.GetVersionAsync(draft.Id))!.Status);
    }

    [Fact]
    public async Task 版本对比应暴露相同JSON下的知识引用变化()
    {
        var (agent, _, source) = await PublishAsync();
        var agents = Agents();
        var target = SysAiAgentVersion.CreateDraft(agent.Id, 2, source.ConfigJson, source.ConfigHash);
        target.Id = ++_nextId;
        await agents.AddVersionAsync(target);
        await agents.ReplaceKnowledgeRefsAsync(target.Id, [700]);
        var handler = new GetSysAiAgentVersionCompareQueryHandler(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql),
            new NullAiAgentSkillStore());

        var result = await handler.Handle(new GetSysAiAgentVersionCompareQuery(source.Id, target.Id),
            CancellationToken.None);

        var difference = Assert.Single(result.Differences);
        Assert.Equal("$.knowledge.ids", difference.Path);
    }

    [Fact]
    public async Task 丢弃草稿应删除版本与知识引用并保留已发布版本()
    {
        var (_, _, published) = await PublishAsync();
        long draftId;
        var originalAgentVersion = (await Agents().GetAsync(published.AgentId))!.Version;
        using (var uow = _fsql.CreateUnitOfWork())
        {
            var store = new AiAgentKnowledgeStore(uow.Orm, new AiAgentVersionDirectory(uow.Orm));
            var agents = new SysAiAgentRepository(uow.Orm, store, _time);
            var agent = (await agents.GetAsync(published.AgentId))!;
            var config = Config();
            var (json, hash) = AiAgentConfigCodec.SerializeDraft(config);
            var draft = SysAiAgentVersion.CreateDraft(agent.Id, 2, json, hash);
            draft.Id = ++_nextId;
            await agents.AddVersionAsync(draft);
            await agents.ReplaceKnowledgeRefsAsync(draft.Id, [700]);
            var mcpStore = new AiAgentMcpStore(uow.Orm, new SnowflakeIdGenerator());
            await mcpStore.ReplaceServerRefsAsync(draft.Id, [9001]);
            draftId = draft.Id;

            await new DiscardSysAiAgentDraftCommandHandler(agents, mcpStore, new NullAiAgentSubAgentStore(),
                new NullAiAgentSkillStore()).Handle(
                new DiscardSysAiAgentDraftCommand(agent.Id, draft.Id, draft.Version ?? 1), CancellationToken.None);
            uow.Commit();
        }

        Assert.Null(await Agents().GetVersionAsync(draftId));
        Assert.Empty(await _fsql.Select<AgentKnowledgeRef>().Where(a => a.AgentVersionId == draftId).ToListAsync());
        Assert.Empty(await _fsql.Select<SysAiAgentMcpRef>().Where(a => a.AgentVersionId == draftId).ToListAsync());
        Assert.Equal(SysAiAgentVersion.Published, (await Agents().GetVersionAsync(published.Id))!.Status);
        Assert.Equal(originalAgentVersion + 1, (await Agents().GetAsync(published.AgentId))!.Version);
    }

    [Fact]
    public async Task 丢弃草稿双CAS失败时必须回滚父版本与知识引用()
    {
        var (_, _, published) = await PublishAsync();
        var originalAgentVersion = (await Agents().GetAsync(published.AgentId))!.Version;
        var setupStore = new AiAgentKnowledgeStore(_fsql, new AiAgentVersionDirectory(_fsql));
        var setupAgents = new SysAiAgentRepository(_fsql, setupStore, _time);
        var setupAgent = (await setupAgents.GetAsync(published.AgentId))!;
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(Config());
        var draft = SysAiAgentVersion.CreateDraft(setupAgent.Id, 2, json, hash);
        draft.Id = ++_nextId;
        await setupAgents.AddVersionAsync(draft);
        await setupAgents.ReplaceKnowledgeRefsAsync(draft.Id, [700]);
        await ReplaceMcpRefsAsync(draft.Id);
        await _fsql.Update<SysAiAgentVersion>().Set(v => v.Version, 2)
            .Where(v => v.Id == draft.Id).ExecuteAffrowsAsync();

        using (var uow = _fsql.CreateUnitOfWork())
        {
            var store = new AiAgentKnowledgeStore(uow.Orm, new AiAgentVersionDirectory(uow.Orm));
            var agents = new SysAiAgentRepository(uow.Orm, store, _time);
            var agent = (await agents.GetAsync(published.AgentId))!;

            await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
                new DiscardSysAiAgentDraftCommandHandler(agents, new AiAgentMcpStore(uow.Orm, new SnowflakeIdGenerator()),
                    new NullAiAgentSubAgentStore(), new NullAiAgentSkillStore()).Handle(
                    new DiscardSysAiAgentDraftCommand(agent.Id, draft.Id, 1), CancellationToken.None).AsTask());
        }

        Assert.NotNull(await Agents().GetVersionAsync(draft.Id));
        Assert.Equal(originalAgentVersion, (await Agents().GetAsync(published.AgentId))!.Version);
        Assert.Equal([700], await _fsql.Select<AgentKnowledgeRef>().Where(a => a.AgentVersionId == draft.Id)
            .ToListAsync(a => a.KnowledgeId));
        Assert.Equal([9001], await _fsql.Select<SysAiAgentMcpRef>().Where(a => a.AgentVersionId == draft.Id)
            .ToListAsync(a => a.McpServerId));
    }

    [Fact]
    public async Task 归档版本CAS失败时必须回滚父智能体版本()
    {
        var (agent, _, published) = await PublishAsync();
        var originalAgentVersion = agent.Version;
        using (var unitOfWork = _fsql.CreateUnitOfWork())
        {
            var handler = new ArchiveSysAiAgentCommandHandler(Agents(unitOfWork.Orm));
            await Assert.ThrowsAsync<ConcurrencyConflictException>(() => handler.Handle(
                new ArchiveSysAiAgentCommand(agent.Id, published.Id, (published.Version ?? 1) - 1),
                CancellationToken.None).AsTask());
        }

        Assert.Equal(originalAgentVersion, (await Agents().GetAsync(agent.Id))!.Version);
        Assert.Equal(SysAiAgentVersion.Published, (await Agents().GetVersionAsync(published.Id))!.Status);
    }

    [Fact]
    public async Task 归档应使运行时不可用并保留快照知识引用()
    {
        var (agent, _, published) = await PublishAsync();
        var agents = Agents();
        var handler = new ArchiveSysAiAgentCommandHandler(agents);

        await handler.Handle(new ArchiveSysAiAgentCommand(agent.Id, published.Id, published.Version ?? 1),
            CancellationToken.None);
        var runtime = new AiAgentRuntimeReader(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql), new NullAiAgentSkillStore());

        Assert.Null(await runtime.GetAsync(agent.Id));
        Assert.Equal(SysAiAgentVersion.Archived, (await agents.GetVersionAsync(published.Id))!.Status);
        Assert.Equal([700, 701], await agents.GetKnowledgeIdsAsync(published.Id));
        Assert.Equal(agent.Version + 1, (await agents.GetAsync(agent.Id))!.Version);
    }

    [Fact]
    public async Task 归档双CAS任一行过期都应失败()
    {
        var (agent, _, published) = await PublishAsync();
        var agents = Agents();
        var staleAgent = (await agents.GetAsync(agent.Id))!;
        var staleVersion = (await agents.GetVersionAsync(published.Id))!;
        var currentAgent = (await agents.GetAsync(agent.Id))!;
        var currentVersion = (await agents.GetVersionAsync(published.Id))!;
        Assert.True(await agents.ArchiveAsync(currentAgent, currentVersion));

        Assert.False(await agents.ArchiveAsync(staleAgent, staleVersion));
        var latestAgent = (await agents.GetAsync(agent.Id))!;
        Assert.False(await agents.ArchiveAsync(latestAgent, staleVersion));
    }

    [Fact]
    public async Task 版本对比应拒绝跨智能体与损坏JSON()
    {
        var first = SysAiAgentVersion.CreateDraft(1, 1, "{}", AiAgentConfigJson.ComputeHash("{}"));
        first.Id = 1;
        var second = SysAiAgentVersion.CreateDraft(2, 1, "{}", AiAgentConfigJson.ComputeHash("{}"));
        second.Id = 2;
        await _fsql.Insert(first).ExecuteAffrowsAsync();
        await _fsql.Insert(second).ExecuteAffrowsAsync();
        var handler = new GetSysAiAgentVersionCompareQueryHandler(_fsql, _knowledge, _mcp, new AiAgentSubAgentStore(_fsql),
            new NullAiAgentSkillStore());

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new GetSysAiAgentVersionCompareQuery(1, 2), CancellationToken.None).AsTask());

        second.AgentId = 1;
        second.ConfigJson = "{";
        await _fsql.Update<SysAiAgentVersion>().Set(version => version.AgentId, 1)
            .Set(version => version.VersionNo, 2)
            .Set(version => version.ConfigJson, "{").Where(version => version.Id == 2).ExecuteAffrowsAsync();
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new GetSysAiAgentVersionCompareQuery(1, 2), CancellationToken.None).AsTask());
    }
}
