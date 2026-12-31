using System.Text.Json;

using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.Application;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.UnitTests.Testing;

using NSubstitute;

namespace MudAdmin.UnitTests.Application.System;

/// <summary>发布校验拆分后的规则、门面编排、可选端口解析与 DI 组合冒烟。</summary>
public sealed class AiAgentPublishSplitTests
{
    private static AiAgentDraftConfig Draft(
        string mode = AiAgentModes.SingleAgent,
        string modelKey = "chat-main",
        AiAgentPromptReference? prompt = null,
        AiAgentKnowledgeConfig? knowledge = null,
        AiAgentOrchestrationConfig? orchestration = null)
        => new(
            mode,
            modelKey,
            prompt ?? new AiAgentPromptReference("system.assistant", 1),
            new AiAgentModelParameters(0.2, 0.9, 2_000),
            knowledge ?? new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, []),
            new AiAgentSkillsConfig(["search"], null),
            orchestration ?? new AiAgentOrchestrationConfig(10, 12_000),
            new AiAgentBasicConfig("你好", [], [], null, null));

    private static string DraftJson(AiAgentDraftConfig? draft = null)
        => AiAgentConfigCodec.SerializeDraft(draft ?? Draft()).Json;

    private static SysAiAgentVersion Version(string? configJson = null, long id = 21)
    {
        var version = SysAiAgentVersion.CreateDraft(1, 1, configJson ?? DraftJson(), new string('a', 64));
        version.Id = id;
        return version;
    }

    private static AiAgentPublishContext Context(
        AiAgentDraftConfig? draft = null,
        IReadOnlyList<long>? subAgentIds = null,
        IReadOnlyList<AiAgentSkillBinding>? skillBindings = null,
        IReadOnlyList<long>? knowledgeIds = null,
        SysAiAgent? agent = null,
        SysAiAgentVersion? version = null)
    {
        var actualAgent = agent ?? SysAiAgent.Create("canary-agent", "测试智能体", null, null);
        actualAgent.Id = actualAgent.Id == 0 ? 1 : actualAgent.Id;
        return new AiAgentPublishContext(
            actualAgent,
            version ?? Version(),
            draft ?? Draft(),
            subAgentIds ?? [],
            skillBindings ?? [],
            knowledgeIds ?? []);
    }

    private static AiModelCatalogItem ChatModel(string modelType = AiModelTypes.Chat, bool enabled = true)
        => new(200, "chat-main", "主模型", modelType, true, enabled, 30, null);

    private static IEnumerable<T> OneOrNone<T>(T? item) where T : class
        => item is null ? [] : [item];

    private static SysAiSkillVersion SkillVersion(long id, long skillId, int versionNo)
    {
        var version = SysAiSkillVersion.Create(skillId, versionNo, "演示技能", "正文", null, id,
            new string('a', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Upload);
        version.Id = id;
        return version;
    }

    [Fact]
    public async Task 提示词规则_草稿一律按引用解析忽略冻结正文()
    {
        var draft = Draft(prompt: new AiAgentPromptReference("system.assistant", 2));
        var json = AiAgentConfigCodec.Freeze(draft,
            new AiAgentPromptSnapshot("system.assistant", 2, "旧冻结正文")).Json;
        var prompts = Substitute.For<ISysAiPromptRepository>();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "最新正文", null);
        prompt.Version = 2;
        prompts.GetByKeyAsync("system.assistant", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiPrompt?>(prompt));
        var rule = new PromptPublishRule(prompts);

        var result = await rule.EvaluateAsync(Context(draft, version: Version(json)), CancellationToken.None);

        Assert.Empty(result.Issues);
        Assert.NotNull(result.Prompt);
        Assert.Equal("最新正文", result.Prompt!.Content);
        Assert.Equal(2, result.Prompt.Version);
        await prompts.Received(1).GetByKeyAsync("system.assistant", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 提示词规则_缺失或不存在时阻断()
    {
        var prompts = Substitute.For<ISysAiPromptRepository>();
        var rule = new PromptPublishRule(prompts);

        var missing = await rule.EvaluateAsync(
            Context(Draft() with { Prompt = null }), CancellationToken.None);
        var emptyKey = await rule.EvaluateAsync(
            Context(Draft() with { Prompt = new AiAgentPromptReference(" ") }), CancellationToken.None);
        var notFound = await rule.EvaluateAsync(Context(), CancellationToken.None);

        Assert.Equal("prompt_missing", Assert.Single(missing.Issues).Code);
        Assert.Equal("智能体未配置提示词", missing.Issues[0].Message);
        Assert.Equal("prompt_missing", Assert.Single(emptyKey.Issues).Code);
        Assert.Equal("prompt_missing", Assert.Single(notFound.Issues).Code);
        Assert.Contains("system.assistant", notFound.Issues[0].Message, StringComparison.Ordinal);
        await prompts.Received(1).GetByKeyAsync("system.assistant", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 提示词规则_版本冲突文案包含当前与锁定版本()
    {
        var prompts = Substitute.For<ISysAiPromptRepository>();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "正文", null);
        prompt.Version = 3;
        prompts.GetByKeyAsync("system.assistant", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiPrompt?>(prompt));
        var rule = new PromptPublishRule(prompts);

        var result = await rule.EvaluateAsync(Context(), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("prompt_version_conflict", issue.Code);
        Assert.Equal(AiAgentPublishIssueLevels.Blocking, issue.Level);
        Assert.Contains("v3", issue.Message, StringComparison.Ordinal);
        Assert.Contains("v1", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 提示词规则_版本号缺失时快照按版本1输出()
    {
        var prompts = Substitute.For<ISysAiPromptRepository>();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "正文", null);
        prompt.Version = null;
        prompts.GetByKeyAsync("system.assistant", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiPrompt?>(prompt));
        var rule = new PromptPublishRule(prompts);

        var result = await rule.EvaluateAsync(
            Context(Draft(prompt: new AiAgentPromptReference("system.assistant", null))), CancellationToken.None);

        Assert.Empty(result.Issues);
        Assert.NotNull(result.Prompt);
        Assert.Equal(1, result.Prompt!.Version);
        Assert.Equal("正文", result.Prompt.Content);
    }

    [Fact]
    public async Task 模型规则_缺失停用与类型非法分别阻断()
    {
        var catalog = Substitute.For<IAiModelCatalog>();
        var rule = new ModelPublishRule(catalog);

        catalog.FindAsync("chat-main", Arg.Any<CancellationToken>()).Returns((AiModelCatalogItem?)null);
        var missing = await rule.EvaluateAsync(Context(), CancellationToken.None);
        catalog.FindAsync("chat-main", Arg.Any<CancellationToken>()).Returns(ChatModel(enabled: false));
        var disabled = await rule.EvaluateAsync(Context(), CancellationToken.None);
        catalog.FindAsync("chat-main", Arg.Any<CancellationToken>()).Returns(ChatModel("embedding"));
        var wrongType = await rule.EvaluateAsync(Context(), CancellationToken.None);
        catalog.FindAsync("chat-main", Arg.Any<CancellationToken>()).Returns(ChatModel("CHAT"));
        var accepted = await rule.EvaluateAsync(Context(), CancellationToken.None);

        Assert.Equal("model_unavailable", Assert.Single(missing.Issues).Code);
        Assert.Equal("模型'chat-main'不存在或未启用", missing.Issues[0].Message);
        Assert.Equal("model_unavailable", Assert.Single(disabled.Issues).Code);
        Assert.Equal("model_type_invalid", Assert.Single(wrongType.Issues).Code);
        Assert.Equal("智能体只能使用 Chat 类型模型", wrongType.Issues[0].Message);
        Assert.Empty(accepted.Issues);
        Assert.NotNull(accepted.Model);
    }

    [Fact]
    public async Task 知识规则_无绑定零问题且不访问端口()
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        var authorizer = Substitute.For<IAiKnowledgeBindingAuthorizer>();
        var rule = new KnowledgePublishRule(OneOrNone(catalog), authorizer);

        var result = await rule.EvaluateAsync(
            Context(knowledgeIds: []), CancellationToken.None);

        Assert.Empty(result.Issues);
        await catalog.DidNotReceiveWithAnyArgs().GetHealthAsync(default!, default);
        await authorizer.DidNotReceiveWithAnyArgs().EnsureCanBindAsync(default!, default);
    }

    [Fact]
    public async Task 知识规则_agentic未绑定知识库给出非阻断提示()
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        var authorizer = Substitute.For<IAiKnowledgeBindingAuthorizer>();
        var rule = new KnowledgePublishRule(OneOrNone(catalog), authorizer);

        var result = await rule.EvaluateAsync(
            Context(
                knowledgeIds: [],
                draft: Draft(knowledge: new AiAgentKnowledgeConfig(RetrievalMode: AiRetrievalModes.Agentic))),
            CancellationToken.None);

        //  ：不阻断发布，但必须提示「有检索工具没资料可查」
        var issue = Assert.Single(result.Issues);
        Assert.Equal("knowledge_bindings_empty", issue.Code);
        Assert.Equal(AiAgentPublishIssueLevels.Warning, issue.Level);
        await catalog.DidNotReceiveWithAnyArgs().GetHealthAsync(default!, default);
        await authorizer.DidNotReceiveWithAnyArgs().EnsureCanBindAsync(default!, default);
    }

    [Fact]
    public async Task 知识规则_目录缺失时按模块缺席阻断()
    {
        var rule = new KnowledgePublishRule([], Substitute.For<IAiKnowledgeBindingAuthorizer>());

        var result = await rule.EvaluateAsync(
            Context(knowledgeIds: [900]), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("knowledge_module_missing", issue.Code);
        Assert.Equal("知识库模块未启用，无法发布绑定了知识库的智能体", issue.Message);
    }

    [Fact]
    public async Task 知识规则_未装配授权端时Null实现转为禁止绑定阻断()
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        var rule = new KnowledgePublishRule([catalog], new NullAiKnowledgeBindingAuthorizer());

        var result = await rule.EvaluateAsync(
            Context(knowledgeIds: [900]), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("knowledge_forbidden", issue.Code);
        Assert.Contains("知识库模块未启用", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 知识规则_单库不提示重排多库按条件提示()
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        var authorizer = Substitute.For<IAiKnowledgeBindingAuthorizer>();
        var rule = new KnowledgePublishRule([catalog], authorizer);

        var single = await rule.EvaluateAsync(Context(knowledgeIds: [900]), CancellationToken.None);
        var multiple = await rule.EvaluateAsync(
            Context(knowledgeIds: [900, 901]), CancellationToken.None);
        var configured = await rule.EvaluateAsync(
            Context(
                Draft(knowledge: new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, null, "rerank-1")),
                knowledgeIds: [900, 901]),
            CancellationToken.None);
        var recallOff = await rule.EvaluateAsync(
            Context(
                Draft(knowledge: new AiAgentKnowledgeConfig(false, 3, 0.4, null, false, null, null)),
                knowledgeIds: [900, 901]),
            CancellationToken.None);

        Assert.Empty(single.Issues);
        Assert.Equal("knowledge_rerank_suggested",
            Assert.Single(multiple.Issues).Code);
        Assert.Equal(AiAgentPublishIssueLevels.Warning, multiple.Issues[0].Level);
        Assert.Empty(configured.Issues);
        Assert.Empty(recallOff.Issues);
        await authorizer.Received(4).EnsureCanBindAsync(
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        await authorizer.Received(3).EnsureCanBindAsync(
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 900, 901 })),
            Arg.Any<CancellationToken>());
        await authorizer.Received(1).EnsureCanBindAsync(
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 900 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 知识规则_授权异常原文转为阻断问题()
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        var authorizer = Substitute.For<IAiKnowledgeBindingAuthorizer>();
        authorizer.EnsureCanBindAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new ServiceException("无权绑定知识库 #900")));
        var rule = new KnowledgePublishRule([catalog], authorizer);

        var result = await rule.EvaluateAsync(Context(knowledgeIds: [900]), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("knowledge_forbidden", issue.Code);
        Assert.Equal("无权绑定知识库 #900", issue.Message);
    }

    [Fact]
    public async Task 知识规则_健康检查各分支按顺序产出()
    {
        var health = new List<AiKnowledgeHealth>
        {
            new(1, "不存在", false, true, true, 1024, 0, 0, 0, 0),
            new(2, "已停用", true, false, true, 1024, 0, 0, 0, 0),
            new(3, "向量停用", true, true, false, 1024, 1, 0, 1, 1),
            new(4, "维度缺失", true, true, true, 0, 1, 1, 0, 0),
            new(5, "正常", true, true, true, 1024, 1, 1, 0, 0),
        };
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>(health));
        var rule = new KnowledgePublishRule([catalog], Substitute.For<IAiKnowledgeBindingAuthorizer>());

        var result = await rule.EvaluateAsync(
            Context(
                Draft(knowledge: new AiAgentKnowledgeConfig(false, 3, 0.4, null, false, null, null)),
                knowledgeIds: [1, 2, 3, 4, 5]),
            CancellationToken.None);

        Assert.Equal(
            [
                "knowledge_unavailable", "knowledge_unavailable", "knowledge_embedding_disabled",
                "knowledge_documents_empty", "knowledge_documents_failed", "knowledge_documents_syncing",
                "knowledge_embedding_dimension",
            ],
            result.Issues.Select(issue => issue.Code));
        Assert.Contains("不存在或已停用：#1 不存在", result.Issues[0].Message, StringComparison.Ordinal);
        Assert.Contains("Embedding 模型已停用", result.Issues[2].Message, StringComparison.Ordinal);
        Assert.Contains("未声明维度", result.Issues[6].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mcp规则_无绑定跳过且端口缺失时阻断()
    {
        var store = Substitute.For<IAiAgentMcpStore>();
        store.GetServerIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));
        var directory = Substitute.For<IAiMcpServerDirectory>();
        var rule = new McpPublishRule(store, OneOrNone(directory));

        var skipped = await rule.EvaluateAsync(Context(), CancellationToken.None);

        Assert.Empty(skipped.Issues);
        await directory.DidNotReceiveWithAnyArgs().ListEnabledAsync(default);

        store.GetServerIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([9001]));
        var missingRule = new McpPublishRule(store, []);
        var missing = await missingRule.EvaluateAsync(Context(), CancellationToken.None);

        var issue = Assert.Single(missing.Issues);
        Assert.Equal("mcp_module_missing", issue.Code);
        Assert.Equal("MCP 服务模块未启用，无法发布绑定了 MCP 服务的智能体", issue.Message);
    }

    [Fact]
    public async Task Mcp规则_启用集合过滤并按顺序拼接不可用编号()
    {
        var store = Substitute.For<IAiAgentMcpStore>();
        store.GetServerIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([4, 2, 1]));
        var directory = Substitute.For<IAiMcpServerDirectory>();
        directory.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiMcpServerConnection>>(
            [
                new AiMcpServerConnection(1, "mcp-1", "https://example.com/1", new Dictionary<string, string>(), 1),
                new AiMcpServerConnection(3, "mcp-3", "https://example.com/3", new Dictionary<string, string>(), 1),
            ]));
        var rule = new McpPublishRule(store, [directory]);

        var result = await rule.EvaluateAsync(Context(), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("mcp_unavailable", issue.Code);
        Assert.Equal("MCP 服务不存在或已停用：4、2", issue.Message);

        store.GetServerIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([1, 3]));
        var allEnabled = await rule.EvaluateAsync(Context(), CancellationToken.None);
        Assert.Empty(allEnabled.Issues);
    }

    [Fact]
    public async Task 子智能体规则_无引用跳过且空实现按漏配诊断()
    {
        var repository = Substitute.For<ISysAiAgentRepository>();
        var rule = new SubAgentPublishRule(repository, new NullAiAgentSubAgentStore());

        var skipped = await rule.EvaluateAsync(Context(subAgentIds: []), CancellationToken.None);
        var emptyHierarchical = await rule.EvaluateAsync(
            Context(Draft(mode: AiAgentModes.Hierarchical)), CancellationToken.None);

        Assert.Empty(skipped.Issues);
        var emptyIssue = Assert.Single(emptyHierarchical.Issues);
        Assert.Equal(AiChatErrorCodes.SubAgentUnavailable, emptyIssue.Code);
        Assert.Equal("hierarchical 模式必须至少引用一个子智能体", emptyIssue.Message);
    }

    [Fact]
    public async Task 子智能体规则_自绑定不存在停用未发布与可见端覆盖检查()
    {
        var repository = Substitute.For<ISysAiAgentRepository>();
        var store = Substitute.For<IAiAgentSubAgentStore>();
        store.GetSubAgentIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));
        var rule = new SubAgentPublishRule(repository, store);
        var agent = SysAiAgent.Create("root-agent", "根助手", null, null,
            visibleDomains: "admin,biz");
        agent.Id = 1;

        var self = await rule.EvaluateAsync(
            Context(Draft(mode: AiAgentModes.Hierarchical), subAgentIds: [1],
                agent: agent), CancellationToken.None);
        Assert.Contains(self.Issues, issue => issue.Code == AiChatErrorCodes.AgentCycleDetected
            && issue.Message == "不能绑定自身为子智能体");

        var missing = await rule.EvaluateAsync(
            Context(Draft(mode: AiAgentModes.Hierarchical), subAgentIds: [2],
                agent: agent), CancellationToken.None);
        Assert.Contains(missing.Issues, issue => issue.Code == AiChatErrorCodes.SubAgentUnavailable
            && issue.Message == "子智能体不存在或已停用：#2");

        var disabled = SysAiAgent.Create("child-agent", "子助手", null, "1");
        disabled.Id = 2;
        repository.GetAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiAgent?>(disabled));
        var disabledResult = await rule.EvaluateAsync(
            Context(Draft(mode: AiAgentModes.Hierarchical), subAgentIds: [2],
                agent: agent), CancellationToken.None);
        Assert.Contains(disabledResult.Issues, issue => issue.Code == AiChatErrorCodes.SubAgentUnavailable
            && issue.Message == "子智能体不存在或已停用：#2");

        var unpublished = SysAiAgent.Create("child-agent", "子助手", null, null, visibleDomains: "admin");
        unpublished.Id = 2;
        repository.GetAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiAgent?>(unpublished));
        var unpublishedResult = await rule.EvaluateAsync(
            Context(Draft(mode: AiAgentModes.Hierarchical), subAgentIds: [2],
                agent: agent), CancellationToken.None);
        Assert.Contains(unpublishedResult.Issues, issue => issue.Code == AiChatErrorCodes.SubAgentUnavailable
            && issue.Message == "子智能体尚未发布，无法被引用：#2");

        var published = Version(id: 200);
        repository.GetPublishedAsync(2, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiAgentVersion?>(published));
        var invisibleResult = await rule.EvaluateAsync(
            Context(Draft(mode: AiAgentModes.Hierarchical), subAgentIds: [2],
                agent: agent), CancellationToken.None);
        Assert.Contains(invisibleResult.Issues, issue => issue.Code == AiChatErrorCodes.SubAgentUnavailable
            && issue.Message.Contains("子智能体「子助手」的适用端不含父智能体的 biz", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 子智能体规则_草稿边与已发布边成环时输出链路()
    {
        var repository = Substitute.For<ISysAiAgentRepository>();
        var store = Substitute.For<IAiAgentSubAgentStore>();
        var child = SysAiAgent.Create("child-agent", "子助手", null, null);
        child.Id = 2;
        var published = Version(id: 200);
        repository.GetAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiAgent?>(child));
        repository.GetPublishedAsync(2, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiAgentVersion?>(published));
        store.GetSubAgentIdsAsync(200, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([1]));
        var rule = new SubAgentPublishRule(repository, store);
        var root = SysAiAgent.Create("root-agent", "根助手", null, null);
        root.Id = 1;

        var result = await rule.EvaluateAsync(
            Context(Draft(mode: AiAgentModes.Hierarchical), subAgentIds: [2],
                agent: root), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal(AiChatErrorCodes.AgentCycleDetected, issue.Code);
        Assert.Equal("子智能体引用存在循环：#1 → #2 → #1", issue.Message);
    }

    [Fact]
    public async Task 技能规则_无绑定直接返回且不读存储或仓储()
    {
        var skills = Substitute.For<ISysAiSkillRepository>();
        var versions = Substitute.For<ISysAiSkillVersionRepository>();
        var grants = Substitute.For<IAiToolGrantProvider>();
        var rule = new SkillPublishRule([skills], [versions], [grants], []);

        var result = await rule.EvaluateAsync(
            Context(skillBindings: []), CancellationToken.None);

        Assert.Empty(result.Issues);
        await skills.DidNotReceiveWithAnyArgs().GetAsync(default, default);
        await versions.DidNotReceiveWithAnyArgs().GetAsync(default, default);
        await grants.DidNotReceiveWithAnyArgs().ListAsync(default);
    }

    [Fact]
    public async Task 技能规则_模块缺失时阻断()
    {
        var rule = new SkillPublishRule([], [], [], []);

        var result = await rule.EvaluateAsync(
            Context(skillBindings: [new AiAgentSkillBinding(501)]), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("skill_module_missing", issue.Code);
        Assert.Equal("技能模块未启用，无法发布绑定了技能的智能体", issue.Message);
    }

    [Fact]
    public async Task 技能规则_版本技能缺失或停用与升级未授权告警()
    {
        var skills = Substitute.For<ISysAiSkillRepository>();
        var versions = Substitute.For<ISysAiSkillVersionRepository>();
        var grants = Substitute.For<IAiToolGrantProvider>();
        var rule = new SkillPublishRule([skills], [versions], [grants], []);
        var binding = new AiAgentSkillBinding(501);

        versions.GetAsync(501, Arg.Any<CancellationToken>()).Returns((SysAiSkillVersion?)null);
        var missingVersion = await rule.EvaluateAsync(
            Context(skillBindings: [binding]), CancellationToken.None);
        Assert.Equal(AiChatErrorCodes.SkillUnavailable, Assert.Single(missingVersion.Issues).Code);
        Assert.Equal("技能版本不存在或已删除：#501", missingVersion.Issues[0].Message);

        var bound = SkillVersion(501, 77, 1);
        versions.GetAsync(501, Arg.Any<CancellationToken>()).Returns(bound);
        skills.GetAsync(77, Arg.Any<CancellationToken>()).Returns((SysAiSkill?)null);
        var missingSkill = await rule.EvaluateAsync(
            Context(skillBindings: [binding]), CancellationToken.None);
        Assert.Equal("技能不存在或已删除：#77", Assert.Single(missingSkill.Issues).Message);

        var skill = SysAiSkill.Create("demo");
        skill.Id = 77;
        skills.GetAsync(77, Arg.Any<CancellationToken>()).Returns(skill);
        versions.GetLatestAsync(77, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(SkillVersion(600, 77, 3)));
        grants.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([]));
        var warnings = await rule.EvaluateAsync(
            Context(skillBindings: [binding]), CancellationToken.None);
        Assert.Equal(["skill_version_outdated", "skill_not_granted"],
            warnings.Issues.Select(issue => issue.Code));
        Assert.All(warnings.Issues, issue => Assert.Equal(AiAgentPublishIssueLevels.Warning, issue.Level));
        Assert.Contains("v1", warnings.Issues[0].Message, StringComparison.Ordinal);
        Assert.Contains("v3", warnings.Issues[0].Message, StringComparison.Ordinal);

        grants.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([new("skill:demo", 5)]));
        var granted = await rule.EvaluateAsync(
            Context(skillBindings: [binding]), CancellationToken.None);
        Assert.Equal(["skill_version_outdated"], granted.Issues.Select(issue => issue.Code));

        grants.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([new("skill:demo", 5)]));
        versions.GetLatestAsync(77, Arg.Any<CancellationToken>()).Returns(bound);
        skill.Disable();
        var disabled = await rule.EvaluateAsync(
            Context(skillBindings: [binding]), CancellationToken.None);
        Assert.Equal("技能已停用：#77 demo", Assert.Single(disabled.Issues).Message);

        var noGrantsRule = new SkillPublishRule([skills], [versions], [], []);
        skill.Enable();
        var noGrantProvider = await noGrantsRule.EvaluateAsync(
            Context(skillBindings: [binding]), CancellationToken.None);
        Assert.Empty(noGrantProvider.Issues);
    }

    [Fact]
    public async Task 技能规则_多绑定问题顺序与绑定顺序一致()
    {
        var skills = Substitute.For<ISysAiSkillRepository>();
        var versions = Substitute.For<ISysAiSkillVersionRepository>();
        var grants = Substitute.For<IAiToolGrantProvider>();
        grants.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([]));
        var skill = SysAiSkill.Create("demo");
        skill.Id = 77;
        skills.GetAsync(77, Arg.Any<CancellationToken>()).Returns(skill);
        var bound = SkillVersion(501, 77, 1);
        versions.GetAsync(501, Arg.Any<CancellationToken>()).Returns(bound);
        versions.GetAsync(502, Arg.Any<CancellationToken>()).Returns((SysAiSkillVersion?)null);
        versions.GetLatestAsync(77, Arg.Any<CancellationToken>()).Returns(bound);
        var rule = new SkillPublishRule([skills], [versions], [grants], []);

        var result = await rule.EvaluateAsync(
            Context(skillBindings: [new AiAgentSkillBinding(501), new AiAgentSkillBinding(502)]),
            CancellationToken.None);

        Assert.Equal(["skill_not_granted", AiChatErrorCodes.SkillUnavailable],
            result.Issues.Select(issue => issue.Code));
    }

    [Fact]
    public async Task 编排规则_config模式不参与且不触发编译()
    {
        var compilePort = CompilePort(new AiOrchestrationCompileIssue("b", "nodes",
            AiWorkflowCompileCodes.DslInvalid, "不应触发"));
        var rule = new OrchestrationPublishRule([compilePort], Models(ChatModel()), Grants());

        var result = await rule.EvaluateAsync(Context(Draft()), CancellationToken.None);

        Assert.Empty(result.Issues);
        Assert.Null(result.Prompt);
        Assert.Null(result.Model);
        compilePort.DidNotReceive().Compile(Arg.Any<AiWorkflowDsl?>());
    }

    [Fact]
    public async Task 编排规则_缺少编译端口时阻断()
    {
        var rule = new OrchestrationPublishRule([], Models(ChatModel()), Grants());

        var result = await rule.EvaluateAsync(
            Context(GraphDraft(Graph(Node("b", AiNodeTypes.Begin, "{}")))), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("orchestration_module_missing", issue.Code);
        Assert.Equal(AiAgentPublishIssueLevels.Blocking, issue.Level);
        Assert.Null(issue.NodeId);
    }

    [Fact]
    public async Task 编排规则_编译失败原样映射问题并携带节点定位()
    {
        var compilePort = CompilePort(new AiOrchestrationCompileIssue("n1", "params.modelKey",
            AiWorkflowCompileCodes.NodeTypeUnknown, "未知节点类型"));
        var rule = new OrchestrationPublishRule([compilePort], Models(ChatModel()), Grants());

        var result = await rule.EvaluateAsync(
            Context(GraphDraft(Graph(Node("n1", "Mystery", "{}")))), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal(AiWorkflowCompileCodes.NodeTypeUnknown, issue.Code);
        Assert.Equal(AiAgentPublishIssueLevels.Blocking, issue.Level);
        Assert.Equal("n1", issue.NodeId);
        Assert.Equal("params.modelKey", issue.Field);
    }

    [Fact]
    public async Task 编排规则_工具未授权时阻断()
    {
        var compilePort = CompilePort();
        var tools = Tools(new AiToolDescriptor("order.create", "创建订单", "创建订单", "业务",
            "business:order.create", RequiresGrant: true));
        var rule = new OrchestrationPublishRule([compilePort], Models(ChatModel()), Grants(), tools);
        var workflow = Graph(
            Node("b", AiNodeTypes.Begin, "{}"),
            Node("t", AiNodeTypes.Tool, """{"toolName":"order.create"}"""));

        var result = await rule.EvaluateAsync(Context(GraphDraft(workflow)), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("node_tool_not_granted", issue.Code);
        Assert.Equal("t", issue.NodeId);
        Assert.Equal("params.toolName", issue.Field);
    }

    [Fact]
    public async Task 编排规则_未装配授权端口时跳过工具核对()
    {
        var compilePort = CompilePort();
        var rule = new OrchestrationPublishRule([compilePort], Models(ChatModel()), []);
        var workflow = Graph(
            Node("b", AiNodeTypes.Begin, "{}"),
            Node("t", AiNodeTypes.Tool, """{"toolName":"order.create"}"""));

        var result = await rule.EvaluateAsync(Context(GraphDraft(workflow)), CancellationToken.None);

        Assert.Empty(result.Issues);
    }

    [Fact]
    public async Task 编排规则_节点模型不存在或非Chat时阻断()
    {
        var compilePort = CompilePort();
        var models = Models(new AiModelCatalogItem(300, "embed-main", "向量模型",
            AiModelTypes.Embedding, false, true, 30, 768));
        var rule = new OrchestrationPublishRule([compilePort], models, Grants());
        var missing = Graph(
            Node("b", AiNodeTypes.Begin, "{}"),
            Node("l1", AiNodeTypes.Llm, """{"modelKey":"ghost"}"""));
        var notChat = Graph(
            Node("b", AiNodeTypes.Begin, "{}"),
            Node("a1", AiNodeTypes.Agent, """{"modelKey":"embed-main"}"""));

        var missingResult = await rule.EvaluateAsync(Context(GraphDraft(missing)), CancellationToken.None);
        var notChatResult = await rule.EvaluateAsync(Context(GraphDraft(notChat)), CancellationToken.None);

        var missingIssue = Assert.Single(missingResult.Issues);
        Assert.Equal("node_model_unavailable", missingIssue.Code);
        Assert.Equal("l1", missingIssue.NodeId);
        Assert.Equal("params.modelKey", missingIssue.Field);
        var typeIssue = Assert.Single(notChatResult.Issues);
        Assert.Equal("node_model_type_invalid", typeIssue.Code);
        Assert.Equal("params.modelKey", typeIssue.Field);
    }

    [Fact]
    public async Task 编排规则_LLM能力声明与模型资产不一致时逐项阻断()
    {
        var compilePort = CompilePort();
        var rule = new OrchestrationPublishRule([compilePort], Models(ChatModel()), Grants());
        var workflow = Graph(
            Node("b", AiNodeTypes.Begin, "{}"),
            Node("l1", AiNodeTypes.Llm,
                """{"modelKey":"chat-main","structuredOutput":{"schemaJson":"{}"},"visualAttachments":true,"reasoningEffort":"high"}"""));

        var result = await rule.EvaluateAsync(Context(GraphDraft(workflow)), CancellationToken.None);

        Assert.Equal(["params.structuredOutput", "params.visualAttachments", "params.reasoningEffort"],
            result.Issues.Select(issue => issue.Field));
        Assert.All(result.Issues, issue =>
        {
            Assert.Equal("node_model_capability_missing", issue.Code);
            Assert.Equal("l1", issue.NodeId);
        });
    }

    [Fact]
    public async Task 编排规则_Agent工具声明与模型资产不一致时阻断()
    {
        var compilePort = CompilePort();
        var rule = new OrchestrationPublishRule([compilePort], Models(ChatModel()), Grants());
        var workflow = Graph(
            Node("b", AiNodeTypes.Begin, "{}"),
            Node("a1", AiNodeTypes.Agent, """{"modelKey":"chat-main","toolNames":["order.create"]}"""));

        var result = await rule.EvaluateAsync(Context(GraphDraft(workflow)), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("node_model_capability_missing", issue.Code);
        Assert.Equal("params.toolNames", issue.Field);
    }

    [Fact]
    public async Task 编排规则_模型能力齐备且工具已授权时通过()
    {
        var compilePort = CompilePort();
        var capable = new AiModelCatalogItem(200, "chat-main", "主模型", AiModelTypes.Chat,
            true, true, 30, null,
            SupportsVision: true, SupportsTools: true, SupportsStructuredOutput: true,
            SupportsReasoning: true);
        var tools = Tools(new AiToolDescriptor("order.create", "创建订单", "创建订单", "业务",
            "business:order.create", RequiresGrant: true));
        var rule = new OrchestrationPublishRule([compilePort], Models(capable), Grants("business:order.create"),
            tools);
        var workflow = Graph(
            Node("b", AiNodeTypes.Begin, "{}"),
            Node("t", AiNodeTypes.Tool, """{"toolName":"order.create"}"""),
            Node("l1", AiNodeTypes.Llm,
                """{"modelKey":"chat-main","structuredOutput":{"schemaJson":"{}"},"visualAttachments":true,"reasoningEffort":"high"}"""),
            Node("a1", AiNodeTypes.Agent, """{"modelKey":"chat-main","toolNames":["order.create"]}"""));

        var result = await rule.EvaluateAsync(Context(GraphDraft(workflow)), CancellationToken.None);

        Assert.Empty(result.Issues);
    }

    private static AiAgentDraftConfig GraphDraft(AiWorkflowDsl workflow)
        => Draft() with { OrchestrationMode = AiOrchestrationModes.Graph, Workflow = workflow };

    private static AiWorkflowDsl Graph(params AiWorkflowNode[] nodes)
        => new(AiWorkflowDsl.SupportedSchemaVersion, nodes, []);

    private static AiWorkflowNode Node(string id, string type, string parameters)
    {
        using var document = JsonDocument.Parse(parameters);
        return new AiWorkflowNode(id, type, $"{id}-{type}", document.RootElement.Clone());
    }

    private static IAiWorkflowCompilePort CompilePort(params AiOrchestrationCompileIssue[] issues)
    {
        var port = Substitute.For<IAiWorkflowCompilePort>();
        port.Compile(Arg.Any<AiWorkflowDsl?>())
            .Returns(new AiOrchestrationCompileResult(issues.Length == 0, issues, "hash", 1, "test"));
        return port;
    }

    private static IAiModelCatalog Models(params AiModelCatalogItem[] items)
    {
        var catalog = Substitute.For<IAiModelCatalog>();
        foreach (var item in items)
        {
            catalog.FindAsync(item.ModelKey, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<AiModelCatalogItem?>(item));
        }
        return catalog;
    }

    private static IEnumerable<IAiToolGrantProvider> Grants(params string[] toolKeys)
    {
        var provider = Substitute.For<IAiToolGrantProvider>();
        provider.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>(
                toolKeys.Select(key => new AiToolGrantEntry(key, 1)).ToArray()));
        return [provider];
    }

    private static IEnumerable<IAiToolCatalog> Tools(params AiToolDescriptor[] items)
    {
        var catalog = Substitute.For<IAiToolCatalog>();
        catalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolDescriptor>>(items));
        return [catalog];
    }

    [Fact]
    public async Task 门面按传入顺序执行规则并聚合首个提示词与模型快照()
    {
        var repository = Substitute.For<ISysAiAgentRepository>();
        repository.GetKnowledgeIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));
        var loader = new AiAgentPublishContextLoader(repository, new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore());
        var order = new List<string>();
        var first = new FakeRule("first", order,
            new AiAgentPublishRuleResult([new AiAgentPublishIssue("first_issue", "warning", "一")]));
        var promptA = new AiAgentPromptSnapshot("system.assistant", 1, "A");
        var promptB = new AiAgentPromptSnapshot("system.assistant", 2, "B");
        var model = ChatModel();
        var second = new FakeRule("second", order,
            new AiAgentPublishRuleResult([new AiAgentPublishIssue("second_issue", "blocking", "二")], promptA));
        var third = new FakeRule("third", order,
            new AiAgentPublishRuleResult([], promptB, model));
        var validator = new AiAgentPublishValidator(loader, [first, second, third]);
        var agent = SysAiAgent.Create("order-agent", "顺序", null, null);
        agent.Id = 1;

        var result = await validator.ValidateAsync(agent, Version(), CancellationToken.None);

        Assert.Equal(["first", "second", "third"], order);
        Assert.Equal(["first_issue", "second_issue"], result.Check.Issues.Select(issue => issue.Code));
        Assert.Equal(promptA, result.Prompt);
        Assert.Equal(model, result.Model);
        Assert.Equal("chat-main", result.Draft.ModelKey);
    }

    [Fact]
    public void 门面未注册任何规则时快速失败()
    {
        var repository = Substitute.For<ISysAiAgentRepository>();
        var loader = new AiAgentPublishContextLoader(repository, new NullAiAgentSubAgentStore(),
            new NullAiAgentSkillStore());

        var exception = Assert.Throws<InvalidOperationException>(
            () => new AiAgentPublishValidator(loader, []));

        Assert.Equal("AI 发布校验规则未注册", exception.Message);
    }

    [Fact]
    public void 能力解析_支持零个与一个并拒绝重复实现()
    {
        var first = Substitute.For<IAiAgentSubAgentStore>();
        var second = Substitute.For<IAiAgentSubAgentStore>();

        Assert.Null(AiCapabilityResolver.SingleOrNone(Array.Empty<IAiAgentSubAgentStore>(),
            "子智能体关系存储"));
        Assert.Same(first, AiCapabilityResolver.SingleOrNone([first], "子智能体关系存储"));
        var exception = Assert.Throws<InvalidOperationException>(
            () => AiCapabilityResolver.SingleOrNone([first, second], "子智能体关系存储"));
        Assert.Contains("AI 发布校验端口配置重复", exception.Message, StringComparison.Ordinal);
        Assert.Contains("子智能体关系存储", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 依赖注入_可选端口双态解析且规则顺序固定()
    {
        using var missing = BuildProvider(withOptionalPorts: false, out var missingServices);
        using var present = BuildProvider(withOptionalPorts: true, out _);
        string[] expectedRules =
        [
            nameof(PromptPublishRule), nameof(ModelPublishRule), nameof(KnowledgePublishRule),
            nameof(McpPublishRule), nameof(SubAgentPublishRule), nameof(SkillPublishRule),
            nameof(OrchestrationPublishRule),
        ];

        using (var scope = missing.CreateScope())
        {
            var rules = scope.ServiceProvider.GetServices<IAiAgentPublishRule>()
                .Select(rule => rule.GetType().Name).ToArray();
            Assert.Equal(expectedRules, rules);
            var validator = scope.ServiceProvider.GetRequiredService<AiAgentPublishValidator>();
            var result = await ValidateAsync(validator);
            Assert.Equal(
                ["knowledge_module_missing", "mcp_module_missing", AiChatErrorCodes.SubAgentUnavailable],
                result.Check.Issues.Select(issue => issue.Code));
        }

        using (var scope = present.CreateScope())
        {
            var validator = scope.ServiceProvider.GetRequiredService<AiAgentPublishValidator>();
            var result = await ValidateAsync(validator);
            Assert.Empty(result.Check.Issues);
        }

        Assert.Equal(ServiceLifetime.Scoped,
            missingServices.Single(descriptor => descriptor.ServiceType == typeof(AiAgentPublishValidator)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped,
            missingServices.Single(descriptor => descriptor.ServiceType == typeof(AiAgentPublishContextLoader)).Lifetime);
        Assert.All(
            missingServices.Where(descriptor => descriptor.ServiceType == typeof(IAiAgentPublishRule)),
            descriptor => Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime));
    }

    [Fact]
    public void 依赖注入_关闭校验器注册时不残留发布校验服务()
    {
        var services = new ServiceCollection();
        services.AddRequiredPorts();
        services.AddMudAdminApplication(registerValidators: false);
        using var provider = ApplicationDiTestHost.BuildProvider(services);

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(AiAgentPublishValidator));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(AiAgentPublishContextLoader));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IAiAgentPublishRule));
        using var scope = provider.CreateScope();
        Assert.Null(scope.ServiceProvider.GetService<AiAgentPublishValidator>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AiSkillVersionPublisher>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AiSkillReferenceGuard>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AiSkillPackageStore>());
    }

    private static ServiceProvider BuildProvider(bool withOptionalPorts, out IServiceCollection services)
    {
        services = new ServiceCollection();
        services.AddRequiredPorts();
        var prompts = Substitute.For<ISysAiPromptRepository>();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "正文", null);
        prompts.GetByKeyAsync("system.assistant", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiPrompt?>(prompt));
        services.AddScoped(_ => prompts);
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("chat-main", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiModelCatalogItem?>(ChatModel()));
        services.AddScoped(_ => models);
        var agents = Substitute.For<ISysAiAgentRepository>();
        agents.GetKnowledgeIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([900]));
        var child = SysAiAgent.Create("child-agent", "子助手", null, null);
        child.Id = 5;
        agents.GetAsync(5, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiAgent?>(child));
        agents.GetPublishedAsync(5, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiAgentVersion?>(Version(id: 500)));
        services.AddScoped(_ => agents);
        var mcp = Substitute.For<IAiAgentMcpStore>();
        mcp.GetServerIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([9001]));
        services.AddScoped(_ => mcp);
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.GetBindingsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiAgentSkillBinding>>([]));
        services.RemoveAll<IAiAgentSkillStore>();
        services.AddScoped(_ => skillStore);

        if (withOptionalPorts)
        {
            var catalog = Substitute.For<IAiKnowledgeCatalog>();
            catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>(
                    [new AiKnowledgeHealth(900, "知识库", true, true, true, 1024, 1, 1, 0, 0)]));
            services.AddScoped(_ => catalog);
            services.AddScoped(_ => Substitute.For<IAiKnowledgeBindingAuthorizer>());
            var directory = Substitute.For<IAiMcpServerDirectory>();
            directory.ListEnabledAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<AiMcpServerConnection>>(
                    [new AiMcpServerConnection(9001, "mcp", "https://example.com/mcp",
                        new Dictionary<string, string>(), 1)]));
            services.AddScoped(_ => directory);
            var subAgents = Substitute.For<IAiAgentSubAgentStore>();
            subAgents.GetSubAgentIdsAsync(21, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<long>>([5]));
            subAgents.GetSubAgentIdsAsync(500, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<long>>([]));
            services.AddScoped(_ => subAgents);
            var grants = Substitute.For<IAiToolGrantProvider>();
            grants.ListAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([]));
            services.AddScoped(_ => grants);
            var compilePort = Substitute.For<IAiWorkflowCompilePort>();
            compilePort.Compile(Arg.Any<AiWorkflowDsl?>())
                .Returns(new AiOrchestrationCompileResult(true, [], "hash", 1, "test"));
            services.AddScoped(_ => compilePort);
        }

        services.AddMudAdminApplication();
        return ApplicationDiTestHost.BuildProvider(services);
    }

    private static Task<AiAgentPublishValidation> ValidateAsync(AiAgentPublishValidator validator)
    {
        var draft = Draft(
            mode: AiAgentModes.Hierarchical,
            orchestration: new AiAgentOrchestrationConfig(10, 12_000, [5]));
        var agent = SysAiAgent.Create("hierarchical-agent", "层级助手", null, null);
        agent.Id = 1;
        return validator.ValidateAsync(agent, Version(DraftJson(draft)), CancellationToken.None);
    }

    private sealed class FakeRule(string name, List<string> order, AiAgentPublishRuleResult result)
        : IAiAgentPublishRule
    {
        public Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
        {
            order.Add(name);
            return Task.FromResult(result);
        }
    }
}
