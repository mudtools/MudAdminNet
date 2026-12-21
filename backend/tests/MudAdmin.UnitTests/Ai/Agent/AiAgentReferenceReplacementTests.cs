using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAgentPublish;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Agent;

/// <summary>
/// 智能体版本四类关系引用（知识库 / MCP / 子智能体 / 技能版本）的覆盖替换链路：
/// 新增草稿、更新草稿、发布、丢弃四条路径逐一确认按关系表唯一真相全量替换。
/// </summary>
public sealed class AiAgentReferenceReplacementTests
{
    private const long AgentId = 500;
    private const long VersionId = 300;

    private static readonly long[] KnowledgeIds = [700, 701];
    private static readonly string[] McpServerIds = ["9002", "9001"];
    private static readonly long[] SubAgentIds = [3, 1, 3];
    private static readonly long[] SkillVersionIds = [5, 4];

    /// <summary>归一后期望值（升序去重），供断言比对。</summary>
    private static readonly long[] ExpectedMcpServerIds = [9001, 9002];
    private static readonly long[] ExpectedSubAgentIds = [1, 3];
    private static readonly long[] ExpectedSkillVersionIds = [4, 5];

    private static SysAiAgent Agent()
    {
        var agent = SysAiAgent.Create("ref-agent", "引用替换", null, null);
        agent.Id = AgentId;
        return agent;
    }

    private static SysAiAgentVersion Draft(SysAiAgent agent, string json, string hash)
    {
        var version = SysAiAgentVersion.CreateDraft(agent.Id, 1, json, hash);
        version.Id = VersionId;
        return version;
    }

    /// <summary>hierarchical 草稿：同时声明四类引用，用于验证保存侧全量落库。</summary>
    private static AiAgentDraftConfig HierarchicalConfig() => new(
        AiAgentModes.Hierarchical,
        "chat-main",
        new AiAgentPromptReference("system.assistant", 1),
        new AiAgentModelParameters(0.2, 0.9, 2_000),
        new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, KnowledgeIds),
        new AiAgentSkillsConfig(["search"], McpServerIds, SkillVersionIds),
        new AiAgentOrchestrationConfig(10, 12_000, SubAgentIds),
        new AiAgentBasicConfig("你好", [], [], null, null));

    /// <summary>single 草稿：技能引用来自关系表回填，用于验证发布侧按关系表冻结。</summary>
    private static AiAgentDraftConfig SingleConfig() => new(
        AiAgentModes.SingleAgent,
        "chat-main",
        new AiAgentPromptReference("system.assistant", 1),
        new AiAgentModelParameters(0.2, 0.9, 2_000),
        new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, []),
        new AiAgentSkillsConfig(["search"], McpServerIds, SkillVersionIds),
        new AiAgentOrchestrationConfig(10, 12_000),
        new AiAgentBasicConfig("你好", [], [], null, null));

    private static SysAiAgentDraftBo Body(bool withAgent) => new()
    {
        AgentId = withAgent ? AgentId : null,
        AgentVersionId = withAgent ? VersionId : null,
        Version = 1,
        AgentKey = "ref-agent",
        Name = "引用替换",
        Config = HierarchicalConfig(),
        KnowledgeIds = KnowledgeIds
    };

    private sealed class Fixture
    {
        public Fixture(AiAgentDraftConfig? publishConfig = null)
        {
            Agent = Agent();
            Repository = Substitute.For<ISysAiAgentRepository>();
            McpStore = Substitute.For<IAiAgentMcpStore>();
            SubAgentStore = Substitute.For<IAiAgentSubAgentStore>();
            SkillStore = Substitute.For<IAiAgentSkillStore>();
            Authorizer = Substitute.For<IAiKnowledgeBindingAuthorizer>();

            Repository.ExistsByKeyAsync("ref-agent", null, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(false));
            Repository.GetAsync(AgentId, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<SysAiAgent?>(Agent));
            Repository.UpdateAsync(Agent, Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
            Repository.GetNextVersionNoAsync(AgentId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(1));
            Repository.GetPublishedAsync(AgentId, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<SysAiAgentVersion?>(null));
            Repository.PublishAsync(Agent, Arg.Any<SysAiAgentVersion>(), Arg.Any<SysAiAgentVersion?>(),
                Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
            Repository.DiscardDraftAsync(Agent, Arg.Any<SysAiAgentVersion>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(true));
            Repository.When(repository => repository.AddAsync(Arg.Any<SysAiAgent>(), Arg.Any<CancellationToken>()))
                .Do(call => call.Arg<SysAiAgent>().Id = AgentId);
            Repository.When(repository => repository.AddVersionAsync(Arg.Any<SysAiAgentVersion>(),
                    Arg.Any<CancellationToken>()))
                .Do(call => call.Arg<SysAiAgentVersion>().Id = VersionId);

            if (publishConfig is not null)
            {
                var (json, hash) = AiAgentConfigCodec.SerializeDraft(publishConfig);
                PublishedDraft = Draft(Agent, json, hash);
                Repository.GetVersionAsync(VersionId, Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult<SysAiAgentVersion?>(PublishedDraft));
            }
        }

        public SysAiAgent Agent { get; }
        public SysAiAgentVersion? PublishedDraft { get; }
        public ISysAiAgentRepository Repository { get; }
        public IAiAgentMcpStore McpStore { get; }
        public IAiAgentSubAgentStore SubAgentStore { get; }
        public IAiAgentSkillStore SkillStore { get; }
        public IAiKnowledgeBindingAuthorizer Authorizer { get; }

        public SysAiAgentDraftCommandHandler DraftHandler()
            => new(Repository, McpStore, Authorizer, SubAgentStore, SkillStore);

        public AiAgentPublishValidator PublishValidator(ISysAiPromptRepository prompts, IAiModelCatalog models)
            => new(
                new AiAgentPublishContextLoader(Repository, new NullAiAgentSubAgentStore(), SkillStore),
                [new PromptPublishRule(prompts), new ModelPublishRule(models)]);

        public PublishSysAiAgentCommandHandler PublishHandler(ISysAiPromptRepository prompts, IAiModelCatalog models)
            => new(Repository, TimeProvider.System, PublishValidator(prompts, models), SkillStore);
    }

    private static ISysAiPromptRepository Prompts()
    {
        var prompts = Substitute.For<ISysAiPromptRepository>();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "冻结正文", null);
        prompt.Id = 11;
        prompts.GetByKeyAsync("system.assistant", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiPrompt?>(prompt));
        return prompts;
    }

    private static IAiModelCatalog Models()
    {
        var catalog = Substitute.For<IAiModelCatalog>();
        catalog.FindAsync("chat-main", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(200, "chat-main", "主模型", AiModelTypes.Chat, true, true, 30, null));
        return catalog;
    }

    [Fact]
    public async Task 新增草稿应按归一结果全量替换四类关系引用()
    {
        var fixture = new Fixture();

        await fixture.DraftHandler().Handle(new CreateSysAiAgentDraftCommand(Body(withAgent: false)),
            CancellationToken.None);

        await fixture.Repository.Received(1).ReplaceKnowledgeRefsAsync(VersionId,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(KnowledgeIds)), Arg.Any<CancellationToken>());
        await fixture.McpStore.Received(1).ReplaceServerRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => ids.SequenceEqual(ExpectedMcpServerIds)), Arg.Any<CancellationToken>());
        await fixture.SubAgentStore.Received(1).ReplaceRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => ids.SequenceEqual(ExpectedSubAgentIds)), Arg.Any<CancellationToken>());
        await fixture.SkillStore.Received(1).ReplaceRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => ids.SequenceEqual(ExpectedSkillVersionIds)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 更新草稿应以最新引用集合覆盖既有引用()
    {
        var fixture = new Fixture();
        var existing = Draft(fixture.Agent,
            AiAgentConfigCodec.SerializeDraft(HierarchicalConfig()).Json,
            AiAgentConfigCodec.SerializeDraft(HierarchicalConfig()).Hash);
        fixture.Repository.GetVersionAsync(VersionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiAgentVersion?>(existing));
        fixture.Repository.UpdateVersionAsync(existing, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        await fixture.DraftHandler().Handle(new UpdateSysAiAgentDraftCommand(Body(withAgent: true)),
            CancellationToken.None);

        await fixture.Repository.Received(1).UpdateVersionAsync(existing, Arg.Any<CancellationToken>());
        await fixture.Repository.Received(1).ReplaceKnowledgeRefsAsync(VersionId,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(KnowledgeIds)), Arg.Any<CancellationToken>());
        await fixture.McpStore.Received(1).ReplaceServerRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => ids.SequenceEqual(ExpectedMcpServerIds)), Arg.Any<CancellationToken>());
        await fixture.SubAgentStore.Received(1).ReplaceRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => ids.SequenceEqual(ExpectedSubAgentIds)), Arg.Any<CancellationToken>());
        await fixture.SkillStore.Received(1).ReplaceRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => ids.SequenceEqual(ExpectedSkillVersionIds)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 发布应按关系表回填的技能引用冻结到发布版本()
    {
        var fixture = new Fixture(SingleConfig());
        fixture.SkillStore.GetBindingsAsync(VersionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiAgentSkillBinding>>([new(5), new(4)]));

        await fixture.PublishHandler(Prompts(), Models())
            .Handle(new PublishSysAiAgentCommand(AgentId, VersionId, 1), CancellationToken.None);

        // 快照 JSON 已剥离技能 ID，发布只能按关系表（回填值）冻结，且保持归一升序
        await fixture.SkillStore.Received(1).ReplaceRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => ids.SequenceEqual(ExpectedSkillVersionIds)), Arg.Any<CancellationToken>());
        await fixture.SubAgentStore.DidNotReceiveWithAnyArgs().ReplaceRefsAsync(default, Array.Empty<long>(), default);
    }

    [Fact]
    public async Task 丢弃草稿应清空三类关系引用且不触碰知识引用()
    {
        var fixture = new Fixture();
        var draft = Draft(fixture.Agent,
            AiAgentConfigCodec.SerializeDraft(HierarchicalConfig()).Json,
            AiAgentConfigCodec.SerializeDraft(HierarchicalConfig()).Hash);
        fixture.Repository.GetVersionAsync(VersionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiAgentVersion?>(draft));

        await new DiscardSysAiAgentDraftCommandHandler(repository: fixture.Repository,
                mcpStore: fixture.McpStore, subAgentStore: fixture.SubAgentStore, skillStore: fixture.SkillStore)
            .Handle(new DiscardSysAiAgentDraftCommand(AgentId, VersionId, 1), CancellationToken.None);

        await fixture.McpStore.Received(1).ReplaceServerRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => !ids.Any()), Arg.Any<CancellationToken>());
        await fixture.SubAgentStore.Received(1).ReplaceRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => !ids.Any()), Arg.Any<CancellationToken>());
        await fixture.SkillStore.Received(1).ReplaceRefsAsync(VersionId,
            Arg.Is<IEnumerable<long>>(ids => !ids.Any()), Arg.Any<CancellationToken>());
        await fixture.Repository.DidNotReceiveWithAnyArgs().ReplaceKnowledgeRefsAsync(default, Array.Empty<long>(), default);
        await fixture.Repository.Received(1).DiscardDraftAsync(fixture.Agent, draft, Arg.Any<CancellationToken>());
    }
}
