using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAgentPublish;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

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

    private static SysAiSkillVersion Version(long id, long skillId, int versionNo)
    {
        var version = SysAiSkillVersion.Create(skillId, versionNo, "演示技能", "正文", null, id,
            new string('a', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Upload);
        version.Id = id;
        return version;
    }

    private static async Task<AiAgentPublishCheckResult> ValidateAsync(IAiToolGrantProvider? grantProvider,
        long boundVersionId = 501, int boundVersionNo = 1, int? latestVersionNo = 1,
        bool skillEnabled = true, bool versionDeleted = false)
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

        var boundVersion = Version(boundVersionId, 77, boundVersionNo);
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
                new SkillPublishRule([skillRepository], [versionRepository], grants)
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
}
