using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

namespace MudAdmin.UnitTests;

public sealed class AiAssetDomainTests
{
    [Fact]
    public void 提示词正文应原样保留且稳定键不可编辑()
    {
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "  第一行\n第二行  ", null);

        prompt.UpdateDetails("新名称", "新正文", null);

        Assert.Equal("system.assistant", prompt.PromptKey);
        Assert.Equal("新正文", prompt.Content);
        Assert.Equal(1, prompt.Version);
    }

    [Fact]
    public void 内置智能体不可删除()
    {
        var agent = SysAiAgent.Create(AiBuiltInAgent.SystemAssistantKey, "系统助手", null, null, true);

        Assert.Throws<DomainException>(() => agent.EnsureCanDelete());
    }

    [Fact]
    public void 非草稿版本不可修改且只能从草稿发布()
    {
        var version = SysAiAgentVersion.CreateDraft(1, 1, "{}", AiAgentConfigJson.ComputeHash("{}"));
        version.Publish(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Throws<DomainException>(() => version.UpdateDraft("{}", AiAgentConfigJson.ComputeHash("{}")));
        Assert.Throws<DomainException>(() => version.Publish(DateTime.UtcNow));
    }
}

/// <summary>AI 资产 SQLite 实库测试：唯一索引、墓碑、CAS、发布冻结与运行时读取。</summary>
public sealed class AiAssetRepositoryTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_asset_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-02T03:04:05Z"));
    private long _nextId = 10_000;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        new AiAssetEntityMappings().Configure(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure(typeof(SysAiPrompt), typeof(SysAiAgent), typeof(SysAiAgentVersion),
            typeof(AgentKnowledgeRef));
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

    private IIdGenerator IdGenerator()
    {
        var generator = Substitute.For<IIdGenerator>();
        generator.NextId().Returns(_ => ++_nextId);
        return generator;
    }

    private SysAiPromptRepository PromptRepository(IFreeSql? orm = null)
        => new(orm ?? _fsql, _time);

    private SysAiAgentRepository AgentRepository(IFreeSql? orm = null)
        => new(orm ?? _fsql, IdGenerator(), _time);

    private async Task<SysAiPrompt> InsertPromptAsync(string content = "初始正文")
    {
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", content, null);
        prompt.Id = 100;
        await PromptRepository().AddAsync(prompt);
        return prompt;
    }

    private static AiAgentDraftConfig DraftConfig()
        => new("single", "chat-main", new AiAgentPromptReference("system.assistant", 1),
            new AiAgentModelParameters(0.2, 0.9, 2_000),
            new AiAgentKnowledgeConfig("always", 3, 0.4, null, null, [700, 701]),
            new AiAgentSkillsConfig(["search"], ["mcp-docs"]),
            new AiAgentOrchestrationConfig(10, 12_000),
            new AiAgentBasicConfig("你好", ["能做什么？"], ["/help"], null, null, false));

    private IAiModelCatalog ModelCatalog()
    {
        var catalog = Substitute.For<IAiModelCatalog>();
        catalog.FindAsync("chat-main", Arg.Any<CancellationToken>()).Returns(
            new AiModelCatalogItem(200, "chat-main", "主模型", AiModelTypes.Chat, true, true, 30, null));
        catalog.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>()).Returns(
            new AiModelCatalogItem(200, "chat-main", "主模型", AiModelTypes.Chat, true, true, 30, null));
        return catalog;
    }

    [Fact]
    public async Task 提示词Key唯一应包含逻辑删除墓碑()
    {
        var repository = PromptRepository();
        var prompt = await InsertPromptAsync();
        Assert.True(await repository.DeleteAsync(prompt));
        Assert.Null(await repository.GetAsync(prompt.Id));
        Assert.True(await repository.ExistsByKeyAsync(prompt.PromptKey));

        var duplicate = SysAiPrompt.Create(prompt.PromptKey, "重复", "正文", null);
        duplicate.Id = 101;
        await Assert.ThrowsAnyAsync<Exception>(() => repository.AddAsync(duplicate));
    }

    [Fact]
    public async Task 提示词更新与删除应使用强CAS且查询过滤墓碑()
    {
        var repository = PromptRepository();
        var prompt = await InsertPromptAsync("  第一行\n第二行  ");
        var loaded = await repository.GetAsync(prompt.Id);
        Assert.NotNull(loaded);
        Assert.Equal("  第一行\n第二行  ", loaded.Content);

        loaded.UpdateDetails("新名称", "新正文", null);
        Assert.True(await repository.UpdateAsync(loaded));
        Assert.Equal(2, loaded.Version);

        var stale = await repository.GetAsync(prompt.Id);
        stale!.MarkExpectedVersion(1);
        stale.UpdateDetails("过期修改", "不应落库", null);
        Assert.False(await repository.UpdateAsync(stale));

        var current = await repository.GetAsync(prompt.Id);
        Assert.Equal("新正文", current!.Content);
        Assert.True(await repository.DeleteAsync(current));
        Assert.False(await repository.DeleteAsync(current));
        Assert.Null(await repository.GetAsync(prompt.Id));
        Assert.Single(await _fsql.Select<SysAiPrompt>().DisableGlobalFilter().ToListAsync());
    }

    [Fact]
    public async Task 发布应冻结正文模型参数并保留独立知识关系()
    {
        using var uow = _fsql.CreateUnitOfWork();
        var prompts = PromptRepository(uow.Orm);
        var agents = AgentRepository(uow.Orm);
        var prompt = await InsertPromptAsync();
        prompt = (await prompts.GetAsync(prompt.Id))!;
        var agent = SysAiAgent.Create("test-agent", "测试智能体", null, null);
        agent.Id = 300;
        await agents.AddAsync(agent);

        var config = DraftConfig();
        var (draftJson, draftHash) = AiAgentConfigCodecAccess.SerializeDraft(config);
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, 1, draftJson, draftHash);
        draft.Id = 400;
        await agents.AddVersionAsync(draft);
        await agents.ReplaceKnowledgeRefsAsync(draft.Id, config.Knowledge!.Ids!);

        var handler = new PublishSysAiAgentCommandHandler(agents, prompts, ModelCatalog(), _time);
        await handler.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, 1), CancellationToken.None);

        prompt.UpdateDetails("系统助手", "发布后的新正文", null);
        Assert.True(await prompts.UpdateAsync(prompt));
        var runtime = new AiAgentRuntimeReader(uow.Orm);
        var published = await runtime.GetByKeyAsync("test-agent");
        Assert.NotNull(published);
        Assert.Equal("初始正文", published.Config.Prompt.Content);
        Assert.Equal("chat-main", published.Config.ModelKey);
        Assert.Equal(0.2, published.Config.Parameters.Temperature);
        Assert.Equal(["search"], published.Config.Skills.ToolNames);
        Assert.Null(published.Config.Knowledge.Ids);
        Assert.Equal([700, 701], published.KnowledgeIds);
        Assert.Equal(AiAgentConfigJson.ComputeHash(publishedVersionJson(published.AgentVersionId)), published.ConfigHash);

        await prompts.DeleteAsync(prompt);
        var frozen = await runtime.GetAsync(agent.Id);
        Assert.Equal("初始正文", frozen!.Config.Prompt.Content);
        uow.Commit();

        string publishedVersionJson(long versionId) =>
            uow.Orm.Select<SysAiAgentVersion>().Where(v => v.Id == versionId).First().ConfigJson;
    }

    [Fact]
    public async Task 再次发布应原子归档旧版且只保留一个已发布版本()
    {
        using var uow = _fsql.CreateUnitOfWork();
        var prompts = PromptRepository(uow.Orm);
        var agents = AgentRepository(uow.Orm);
        await InsertPromptAsync();
        var prompt = await prompts.GetByKeyAsync("system.assistant");
        var agent = SysAiAgent.Create("version-agent", "版本智能体", null, null);
        agent.Id = 300;
        await agents.AddAsync(agent);

        async Task<long> PublishDraftAsync(int versionNo)
        {
            var (json, hash) = AiAgentConfigCodecAccess.SerializeDraft(DraftConfig());
            var draft = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, json, hash);
            draft.Id = 400 + versionNo;
            await agents.AddVersionAsync(draft);
            await agents.ReplaceKnowledgeRefsAsync(draft.Id, [700, 701]);
            var handler = new PublishSysAiAgentCommandHandler(agents, prompts, ModelCatalog(), _time);
            await handler.Handle(new PublishSysAiAgentCommand(agent.Id, draft.Id, 1), CancellationToken.None);
            return draft.Id;
        }

        var first = await PublishDraftAsync(1);
        var second = await PublishDraftAsync(2);
        agent = (await agents.GetAsync(agent.Id))!;
        var versions = await uow.Orm.Select<SysAiAgentVersion>().Where(v => v.AgentId == agent.Id).ToListAsync();
        Assert.Single(versions.Where(v => v.Status == SysAiAgentVersion.Published));
        Assert.Equal(SysAiAgentVersion.Archived, versions.Single(v => v.Id == first).Status);
        Assert.Equal(SysAiAgentVersion.Published, versions.Single(v => v.Id == second).Status);
        Assert.NotNull(versions.Single(v => v.Id == first).PublishedAt);
        uow.Commit();
    }

    [Fact]
    public async Task 知识引用组合键唯一且删除校验只统计草稿和已发布版本()
    {
        var agents = AgentRepository();
        var agent = SysAiAgent.Create("knowledge-agent", "知识智能体", null, null);
        agent.Id = 300;
        await agents.AddAsync(agent);
        var (json, hash) = AiAgentConfigCodecAccess.SerializeDraft(DraftConfig());
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, 1, json, hash);
        draft.Id = 400;
        await agents.AddVersionAsync(draft);
        await agents.ReplaceKnowledgeRefsAsync(draft.Id, [700, 701]);
        Assert.True(await agents.IsKnowledgeReferencedAsync(700));

        var duplicate = new AgentKnowledgeRef { Id = 999, AgentVersionId = 400, KnowledgeId = 700 };
        await Assert.ThrowsAnyAsync<Exception>(() => _fsql.Insert(duplicate).ExecuteAffrowsAsync());

        draft.Publish(_time.GetUtcNow().UtcDateTime);
        draft.Archive();
        await _fsql.Update<SysAiAgentVersion>().Set(v => v.Status, SysAiAgentVersion.Archived)
            .Where(v => v.Id == draft.Id).ExecuteAffrowsAsync();
        Assert.False(await agents.IsKnowledgeReferencedAsync(700));
    }

    [Fact]
    public async Task 默认模型缺失时应只补资产待模型配置后再次补发布()
    {
        var prompts = PromptRepository();
        var agents = AgentRepository();
        var unitOfWork = Substitute.For<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
        unitOfWork.BeginAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        unitOfWork.CommitAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var catalog = Substitute.For<IAiModelCatalog>();
        catalog.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>()).Returns((AiModelCatalogItem?)null);
        var seeds = AiAssetInstallSeeds.Assets;
        var service = new AiAssetSeedService(prompts, agents, catalog, IdGenerator(), unitOfWork, _time,
            NullLogger<AiAssetSeedService>.Instance);

        await service.SyncAsync(seeds, CancellationToken.None);
        Assert.NotNull(await prompts.GetByKeyAsync(seeds.Prompt.PromptKey));
        Assert.NotNull(await agents.GetByKeyAsync(seeds.Agent.AgentKey));
        Assert.Empty(await _fsql.Select<SysAiAgentVersion>().Where(v => v.AgentId == seeds.Agent.Id).ToListAsync());

        catalog.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>()).Returns(
            new AiModelCatalogItem(200, "chat-main", "主模型", AiModelTypes.Chat, true, true, 30, null));
        await service.SyncAsync(seeds, CancellationToken.None);
        var version = Assert.Single(await _fsql.Select<SysAiAgentVersion>()
            .Where(v => v.AgentId == seeds.Agent.Id).ToListAsync());
        Assert.Equal(SysAiAgentVersion.Published, version.Status);
    }

    [Fact]
    public async Task 内置种子应幂等且不覆盖已有发布快照()
    {
        var prompts = PromptRepository();
        var agents = AgentRepository();
        var unitOfWork = Substitute.For<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
        unitOfWork.BeginAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        unitOfWork.CommitAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var seeds = AiAssetInstallSeeds.Assets;
        var service = new AiAssetSeedService(prompts, agents, ModelCatalog(), IdGenerator(), unitOfWork, _time,
            NullLogger<AiAssetSeedService>.Instance);

        await service.SyncAsync(seeds, CancellationToken.None);
        var first = await _fsql.Select<SysAiAgentVersion>().Where(v => v.AgentId == seeds.Agent.Id).FirstAsync();
        Assert.Equal("chat-main", AiAgentConfigJson.Deserialize<AiAgentSnapshot>(first.ConfigJson).ModelKey);
        var prompt = await prompts.GetByKeyAsync(seeds.Prompt.PromptKey);
        prompt!.UpdateDetails("用户修改", "用户正文", null);
        await prompts.UpdateAsync(prompt);

        await service.SyncAsync(seeds, CancellationToken.None);
        var versions = await _fsql.Select<SysAiAgentVersion>().Where(v => v.AgentId == seeds.Agent.Id).ToListAsync();
        var version = Assert.Single(versions);
        Assert.Equal(first.Id, version.Id);
        Assert.Equal(seeds.Prompt.Content, AiAgentConfigJson.Deserialize<AiAgentSnapshot>(version.ConfigJson).Prompt.Content);
        Assert.Single(await _fsql.Select<SysAiPrompt>().Where(p => p.PromptKey == seeds.Prompt.PromptKey).ToListAsync());
        Assert.Single(await _fsql.Select<SysAiAgent>().Where(a => a.AgentKey == seeds.Agent.AgentKey).ToListAsync());
    }
}

/// <summary>测试侧复用配置归一入口，避免测试自行复制业务规则。</summary>
internal static class AiAgentConfigCodecAccess
{
    public static (string Json, string Hash) SerializeDraft(AiAgentDraftConfig config)
    {
        var json = AiAgentConfigJson.Serialize(config);
        return (json, AiAgentConfigJson.ComputeHash(json));
    }
}
