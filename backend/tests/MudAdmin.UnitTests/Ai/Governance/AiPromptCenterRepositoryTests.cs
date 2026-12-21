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

using MudAdmin.UnitTests.Testing.TestDoubles;
using MudAdmin.UnitTests.Testing;
using MudAdmin.Domain.AI;
namespace MudAdmin.UnitTests.Ai.Governance;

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
