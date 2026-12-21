using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAgentPublish;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;

using MudAdmin.SharedKernel.Domain;
using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Agent;

/// <summary>
/// 发布体检技能校验：未授权告警、落后最新版本告警、缺失/停用阻断。
/// </summary>
public sealed class AiAgentSkillGrantValidationTests
{
    private static AiAgentDraftConfig Config() => new(
        "single",
        "chat-main",
        new AiAgentPromptReference("system.assistant", 1),
        new AiAgentModelParameters(0.2, 0.9, 2_000),
        new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, []),
        new AiAgentSkillsConfig(["search"], null),
        new AiAgentOrchestrationConfig(10, 12_000),
        new AiAgentBasicConfig("你好", [], [], null, null));

    private static SysAiSkillVersion Version(long id, long skillId, int versionNo,
        AiSkillMetadata? metadata = null)
    {
        var version = SysAiSkillVersion.Create(skillId, versionNo, "演示技能", "正文", null, id,
            new string('a', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Upload,
            metadata?.Serialize());
        version.Id = id;
        return version;
    }

    private static async Task<AiAgentPublishCheckResult> ValidateAsync(IAiToolGrantProvider? grantProvider,
        long boundVersionId = 501, int boundVersionNo = 1, int? latestVersionNo = 1,
        bool skillEnabled = true, bool versionDeleted = false, AiSkillMetadata? boundMetadata = null)
    {
        var agents = Substitute.For<ISysAiAgentRepository>();
        agents.GetKnowledgeIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));

        var prompts = Substitute.For<ISysAiPromptRepository>();
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "冻结正文", null);
        prompt.Id = 11;
        prompts.GetByKeyAsync("system.assistant", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiPrompt?>(prompt));

        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("chat-main", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(200, "chat-main", "主模型", AiModelTypes.Chat, true, true, 30, null));

        var mcp = Substitute.For<IAiAgentMcpStore>();
        mcp.GetServerIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));

        var boundVersion = Version(boundVersionId, 77, boundVersionNo, boundMetadata);
        if (versionDeleted)
        {
            boundVersion.DelFlag = "1";
        }
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.GetBindingsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiAgentSkillBinding>>([new(boundVersionId)]));

        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var skill = SysAiSkill.Create("demo");
        skill.Id = 77;
        if (!skillEnabled)
        {
            skill.Disable();
        }
        skillRepository.GetAsync(77, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiSkill?>(skill));

        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetAsync(boundVersionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(versionDeleted ? null : boundVersion));
        versionRepository.GetLatestAsync(77, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(
                latestVersionNo is null ? null : Version(600, 77, latestVersionNo.Value)));

        IEnumerable<IAiToolGrantProvider> grants = grantProvider is null ? [] : [grantProvider];
        var validator = new AiAgentPublishValidator(
            new AiAgentPublishContextLoader(agents, new NullAiAgentSubAgentStore(), skillStore),
            [
                new PromptPublishRule(prompts),
                new ModelPublishRule(models),
                new KnowledgePublishRule([], Substitute.For<IAiKnowledgeBindingAuthorizer>()),
                new McpPublishRule(mcp, []),
                new SubAgentPublishRule(agents, new NullAiAgentSubAgentStore()),
                new SkillPublishRule([skillRepository], [versionRepository], grants, [])
            ]);

        var agent = SysAiAgent.Create("skill-grant-agent", "技能授权", null, null);
        agent.Id = 1;
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(Config());
        var version = SysAiAgentVersion.CreateDraft(agent.Id, 1, json, hash);
        version.Id = 21;

        return (await validator.ValidateAsync(agent, version, CancellationToken.None)).Check;
    }

    [Fact]
    public async Task 绑定未授权技能产出不阻断的skill_not_granted告警()
    {
        var grantProvider = Substitute.For<IAiToolGrantProvider>();
        grantProvider.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([]));

        var check = await ValidateAsync(grantProvider);

        Assert.False(check.HasBlocking);
        Assert.Contains(check.Issues, issue =>
            issue.Code == "skill_not_granted" && issue.Level == AiAgentPublishIssueLevels.Warning);
    }

    [Fact]
    public async Task 已授权技能不产出skill_not_granted告警()
    {
        var grantProvider = Substitute.For<IAiToolGrantProvider>();
        grantProvider.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([new("skill:demo", 5)]));

        var check = await ValidateAsync(grantProvider);

        Assert.DoesNotContain(check.Issues, issue => issue.Code == "skill_not_granted");
    }

    [Fact]
    public async Task 绑定版本落后最新版本时产出不阻断的skill_version_outdated告警()
    {
        var grantProvider = Substitute.For<IAiToolGrantProvider>();
        grantProvider.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([new("skill:demo", 5)]));

        var check = await ValidateAsync(grantProvider, boundVersionNo: 1, latestVersionNo: 3);

        Assert.False(check.HasBlocking);
        var issue = Assert.Single(check.Issues, item => item.Code == "skill_version_outdated");
        Assert.Equal(AiAgentPublishIssueLevels.Warning, issue.Level);
        Assert.Contains("v1", issue.Message, StringComparison.Ordinal);
        Assert.Contains("v3", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 绑定技能用途重叠时产出不阻断的skill_conflict告警()
    {
        var overlap = new AiSkillMetadata { Intents = ["报表"], Tags = ["报表", "数据"] };
        var versionA = SysAiSkillVersion.Create(77, 1, "报表技能A", "正文A", null, 501,
            new string('a', 64), 1, null, AiSkillVersionSources.Upload, overlap.Serialize());
        versionA.Id = 501;
        var versionB = SysAiSkillVersion.Create(78, 1, "报表技能B", "正文B", null, 502,
            new string('b', 64), 1, null, AiSkillVersionSources.Upload, overlap.Serialize());
        versionB.Id = 502;

        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var skillA = SysAiSkill.Create("report-a");
        skillA.Id = 77;
        skillRepository.GetAsync(77, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(skillA));
        var skillB = SysAiSkill.Create("report-b");
        skillB.Id = 78;
        skillRepository.GetAsync(78, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(skillB));

        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetAsync(501, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(versionA));
        versionRepository.GetAsync(502, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(versionB));
        versionRepository.GetLatestAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));

        var grants = Substitute.For<IAiToolGrantProvider>();
        grants.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>((
                new AiToolGrantEntry[] { new("skill:report-a", 1), new("skill:report-b", 1) })));

        var rule = new SkillPublishRule([skillRepository], [versionRepository], [grants], []);
        var context = new AiAgentPublishContext(null!, null!, null!, [],
            [new AiAgentSkillBinding(501), new AiAgentSkillBinding(502)], []);

        var result = await rule.EvaluateAsync(context, CancellationToken.None);

        Assert.DoesNotContain(result.Issues, item => item.Level == AiAgentPublishIssueLevels.Blocking);
        var issue = Assert.Single(result.Issues, item => item.Code == AiSkillConflictDetector.IssueCode);
        Assert.Equal(AiAgentPublishIssueLevels.Warning, issue.Level);
        Assert.Contains("report-a", issue.Message, StringComparison.Ordinal);
        Assert.Contains("report-b", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 技能声明的MCP服务不可用时产出不阻断的skill_mcp_unavailable告警()
    {
        var metadata = new AiSkillMetadata { McpServerIds = ["9001", "abc"] };
        var version = SysAiSkillVersion.Create(77, 1, "mcp技能", "正文", null, 501,
            new string('a', 64), 1, null, AiSkillVersionSources.Upload, metadata.Serialize());
        version.Id = 501;

        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var skill = SysAiSkill.Create("mcp-demo");
        skill.Id = 77;
        skillRepository.GetAsync(77, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(skill));

        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetAsync(501, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(version));
        versionRepository.GetLatestAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));

        var grants = Substitute.For<IAiToolGrantProvider>();
        grants.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([new("skill:mcp-demo", 1)]));

        var directory = Substitute.For<IAiMcpServerDirectory>();
        directory.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiMcpServerConnection>>
            ([new AiMcpServerConnection(9002, "其他服务", "http://localhost",
                new Dictionary<string, string>(), 1)]));

        var rule = new SkillPublishRule([skillRepository], [versionRepository], [grants], [directory]);
        var context = new AiAgentPublishContext(null!, null!, null!, [],
            [new AiAgentSkillBinding(501)], []);

        var result = await rule.EvaluateAsync(context, CancellationToken.None);

        Assert.DoesNotContain(result.Issues, item => item.Level == AiAgentPublishIssueLevels.Blocking);
        var issue = Assert.Single(result.Issues, item => item.Code == "skill_mcp_unavailable");
        Assert.Equal(AiAgentPublishIssueLevels.Warning, issue.Level);
        // 合法但未启用的 ID 与非法声明值都按不可用提示，原始文本保留便于修正
        Assert.Contains("9001", issue.Message, StringComparison.Ordinal);
        Assert.Contains("abc", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 技能未声明MCP依赖时不查询MCP目录()
    {
        var version = SysAiSkillVersion.Create(77, 1, "普通技能", "正文", null, 501,
            new string('a', 64), 1, null, AiSkillVersionSources.Upload, null);
        version.Id = 501;

        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var skill = SysAiSkill.Create("plain-demo");
        skill.Id = 77;
        skillRepository.GetAsync(77, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(skill));

        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetAsync(501, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(version));
        versionRepository.GetLatestAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));

        var grants = Substitute.For<IAiToolGrantProvider>();
        grants.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([new("skill:plain-demo", 1)]));
        var directory = Substitute.For<IAiMcpServerDirectory>();

        var rule = new SkillPublishRule([skillRepository], [versionRepository], [grants], [directory]);
        var context = new AiAgentPublishContext(null!, null!, null!, [],
            [new AiAgentSkillBinding(501)], []);

        var result = await rule.EvaluateAsync(context, CancellationToken.None);

        Assert.DoesNotContain(result.Issues, item => item.Code == "skill_mcp_unavailable");
        await directory.DidNotReceiveWithAnyArgs().ListEnabledAsync(default);
    }

    [Fact]
    public async Task 技能停用或绑定版本删除时阻断发布()
    {
        var grantProvider = Substitute.For<IAiToolGrantProvider>();
        grantProvider.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([new("skill:demo", 5)]));

        var disabled = await ValidateAsync(grantProvider, skillEnabled: false);
        Assert.True(disabled.HasBlocking);
        Assert.Contains(disabled.Issues, issue =>
            issue.Code == AiChatErrorCodes.SkillUnavailable && issue.Level == AiAgentPublishIssueLevels.Blocking);

        var deleted = await ValidateAsync(grantProvider, versionDeleted: true);
        Assert.True(deleted.HasBlocking);
        Assert.Contains(deleted.Issues, issue =>
            issue.Code == AiChatErrorCodes.SkillUnavailable && issue.Level == AiAgentPublishIssueLevels.Blocking);
    }

    [Fact]
    public async Task 技能声明的工具未授权产出不阻断的skill_tool_not_granted告警()
    {
        var grantProvider = Substitute.For<IAiToolGrantProvider>();
        grantProvider.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>
            ([new("skill:demo", 5), new("business:query_contract", 5)]));
        var metadata = new AiSkillMetadata { BoundTools = ["business:query_contract", "business:write_contract"] };

        var check = await ValidateAsync(grantProvider, boundMetadata: metadata);

        Assert.False(check.HasBlocking);
        var issue = Assert.Single(check.Issues, item => item.Code == "skill_tool_not_granted");
        Assert.Equal(AiAgentPublishIssueLevels.Warning, issue.Level);
        Assert.Contains("business:write_contract", issue.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("business:query_contract", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 技能声明的工具全部已授权时不产出skill_tool_not_granted告警()
    {
        var grantProvider = Substitute.For<IAiToolGrantProvider>();
        grantProvider.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>
            ([new("skill:demo", 5), new("business:query_contract", 5)]));
        var metadata = new AiSkillMetadata { BoundTools = ["business:query_contract"] };

        var check = await ValidateAsync(grantProvider, boundMetadata: metadata);

        Assert.DoesNotContain(check.Issues, issue => issue.Code == "skill_tool_not_granted");
    }
}
