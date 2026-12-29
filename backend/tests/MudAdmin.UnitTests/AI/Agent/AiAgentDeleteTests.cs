using System.Globalization;

using FreeSql;

using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.UnitTests.Testing.TestDoubles;

using NSubstitute;

namespace MudAdmin.UnitTests.AI.Agent;

public sealed class AiAgentDeleteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_delete_{Guid.NewGuid():N}.db");
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-02T03:04:05Z", CultureInfo.InvariantCulture));
    private readonly FakeAgentKnowledgeStore _knowledge = new();
    private IFreeSql _fsql = null!;
    private SysAiAgentRepository _agents = null!;
    private AiAgentSubAgentStore _subAgents = null!;
    private IAiAgentMcpStore _mcp = null!;
    private IAiAgentSkillStore _skills = null!;
    private ISysJobRepository _jobs = null!;
    private long _nextId = 10_000;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}").Build();
        AuditAop.Register(_fsql, _time);
        new AiAssetEntityMappings().Configure(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", value => value.DelFlag == "0");
        _fsql.CodeFirst.SyncStructure(typeof(SysAiAgent), typeof(SysAiAgentVersion),
            typeof(AgentKnowledgeRef), typeof(AgentSubAgentRef));
        _agents = new SysAiAgentRepository(_fsql, _knowledge, _time);
        _subAgents = new AiAgentSubAgentStore(_fsql);
        _mcp = Substitute.For<IAiAgentMcpStore>();
        _skills = Substitute.For<IAiAgentSkillStore>();
        _jobs = Substitute.For<ISysJobRepository>();
        _jobs.ListByExecutorNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysJob>>([]));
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

    private DeleteSysAiAgentCommandHandler Handler()
        => new(_agents, _mcp, _subAgents, _skills, _jobs);

    private async Task<SysAiAgent> AddAgentAsync(string agentKey, string name)
    {
        var agent = SysAiAgent.Create(agentKey, name, null, null);
        agent.Id = ++_nextId;
        await _agents.AddAsync(agent);
        return (await _agents.GetAsync(agent.Id))!;
    }

    private async Task<SysAiAgentVersion> AddDraftAsync(SysAiAgent agent, int versionNo)
    {
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, "{}", new string('a', 64));
        draft.Id = ++_nextId;
        await _agents.AddVersionAsync(draft);
        return (await _agents.GetVersionAsync(draft.Id))!;
    }

    private async Task<SysAiAgentVersion> AddPublishedAsync(SysAiAgent agent, int versionNo)
    {
        var published = await AddDraftAsync(agent, versionNo);
        published.Publish(_time.GetUtcNow().UtcDateTime);
        var current = (await _agents.GetAsync(agent.Id))!;
        Assert.True(await _agents.PublishAsync(current, published, null, _time.GetUtcNow().UtcDateTime));
        return (await _agents.GetVersionAsync(published.Id))!;
    }

    private static SysJob AutomationJob(string name, long agentId, bool paused) => new()
    {
        JobId = 100,
        JobKey = "custom-100",
        JobName = name,
        ExecutorName = AiAgentRunTaskOptions.ExecutorName,
        JobParams = $"{{\"agentId\":{agentId.ToString(CultureInfo.InvariantCulture)},\"taskPrompt\":\"巡检\"}}",
        Paused = paused
    };

    [Fact]
    public async Task 删除带草稿与已发布版本的智能体应丢弃草稿并归档发布版()
    {
        var agent = await AddAgentAsync("delete-with-versions", "待删除智能体");
        var published = await AddPublishedAsync(agent, 1);
        var draft = await AddDraftAsync(agent, 2);
        await _agents.ReplaceKnowledgeRefsAsync(draft.Id, [700, 701]);
        _jobs.ListByExecutorNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysJob>>(
                [AutomationJob("已暂停任务", agent.Id, paused: true)]));
        agent = (await _agents.GetAsync(agent.Id))!;

        await Handler().Handle(new DeleteSysAiAgentCommand([agent.Id], [agent.Version ?? 1]),
            CancellationToken.None);

        var rawAgent = await _fsql.Select<SysAiAgent>().DisableGlobalFilter()
            .Where(a => a.Id == agent.Id).FirstAsync();
        Assert.NotNull(rawAgent);
        Assert.Equal("1", rawAgent!.DelFlag);
        var archived = await _agents.GetVersionAsync(published.Id);
        Assert.NotNull(archived);
        Assert.Equal(SysAiAgentVersion.Archived, archived!.Status);
        Assert.Equal("{}", archived.ConfigJson);
        Assert.Null(await _agents.GetVersionAsync(draft.Id));
        Assert.Empty(await _knowledge.GetIdsAsync(draft.Id));
    }

    [Fact]
    public async Task 仅被草稿引用为子智能体时应自动解除引用并允许删除()
    {
        var child = await AddAgentAsync("sub-child", "子智能体");
        var parent = await AddAgentAsync("sub-parent", "父智能体");
        var parentDraft = await AddDraftAsync(parent, 1);
        await _subAgents.ReplaceRefsAsync(parentDraft.Id, [child.Id]);

        await Handler().Handle(new DeleteSysAiAgentCommand([child.Id], [child.Version ?? 1]),
            CancellationToken.None);

        Assert.Null(await _agents.GetAsync(child.Id));
        Assert.Empty(await _subAgents.GetSubAgentIdsAsync(parentDraft.Id));
    }

    [Fact]
    public async Task 被已发布版本引用为子智能体时应拒绝删除()
    {
        var child = await AddAgentAsync("sub-child", "子智能体");
        var parent = await AddAgentAsync("sub-parent", "父智能体");
        var parentVersion = await AddDraftAsync(parent, 1);
        await _subAgents.ReplaceRefsAsync(parentVersion.Id, [child.Id]);
        parentVersion.Publish(_time.GetUtcNow().UtcDateTime);
        Assert.True(await _agents.PublishAsync(parent, parentVersion, null, _time.GetUtcNow().UtcDateTime));
        var published = (await _agents.GetVersionAsync(parentVersion.Id))!;
        Assert.Equal(SysAiAgentVersion.Published, published.Status);

        var ex = await Assert.ThrowsAsync<ServiceException>(() =>
            Handler().Handle(new DeleteSysAiAgentCommand([child.Id], [child.Version ?? 1]),
                CancellationToken.None).AsTask());

        Assert.Contains("已发布版本引用为子智能体", ex.Message, StringComparison.Ordinal);
        Assert.Contains("父智能体", ex.Message, StringComparison.Ordinal);
        Assert.NotNull(await _agents.GetAsync(child.Id));
    }

    [Fact]
    public async Task 被启用中的自动运行任务引用时应拒绝删除()
    {
        var agent = await AddAgentAsync("job-agent", "任务智能体");
        _jobs.ListByExecutorNameAsync(AiAgentRunTaskOptions.ExecutorName, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysJob>>(
                [AutomationJob("每日巡检", agent.Id, paused: false)]));

        var ex = await Assert.ThrowsAsync<ServiceException>(() =>
            Handler().Handle(new DeleteSysAiAgentCommand([agent.Id], [agent.Version ?? 1]),
                CancellationToken.None).AsTask());

        Assert.Contains("每日巡检", ex.Message, StringComparison.Ordinal);
        Assert.NotNull(await _agents.GetAsync(agent.Id));
    }

    [Fact]
    public async Task 内置智能体仍应拒绝删除()
    {
        var builtIn = SysAiAgent.Create("built-in", "内置助手", null, null);
        builtIn.Id = ++_nextId;
        builtIn.IsBuiltIn = true;
        await _agents.AddAsync(builtIn);

        await Assert.ThrowsAsync<DomainException>(() =>
            Handler().Handle(new DeleteSysAiAgentCommand([builtIn.Id], [builtIn.Version ?? 1]),
                CancellationToken.None).AsTask());
        Assert.NotNull(await _agents.GetAsync(builtIn.Id));
    }
}
