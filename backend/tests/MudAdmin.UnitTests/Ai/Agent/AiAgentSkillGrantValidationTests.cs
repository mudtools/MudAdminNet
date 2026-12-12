using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Agent;

/// <summary>
/// P1-3：发布体检对「绑定技能未授权给任何角色」给出不阻断的 <c>skill_not_granted</c> Warning。
/// 复用 <see cref="IAiToolGrantProvider.ListAsync"/> 的全量授权键判定，不新增端口。
/// </summary>
public sealed class AiAgentSkillGrantValidationTests
{
    /// <summary>构造一份不含知识库引用、单个技能绑定（技能名 demo）的可校验草稿。</summary>
    private static AiAgentDraftConfig Config() => new(
        "single",
        "chat-main",
        new AiAgentPromptReference("system.assistant", 1),
        new AiAgentModelParameters(0.2, 0.9, 2_000),
        new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, []),
        new AiAgentSkillsConfig(["search"], null),
        new AiAgentOrchestrationConfig(10, 12_000),
        new AiAgentBasicConfig("你好", [], [], null, null));

    private static async Task<AiAgentPublishCheckResult> ValidateAsync(IAiToolGrantProvider? grantProvider)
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

        // 绑定一个技能版本行（Id=501，Name=demo），名称即授权键来源 skill:demo
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.GetBindingsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiAgentSkillBinding>>([new(501)]));

        var skillPackageRepository = Substitute.For<ISysAiSkillPackageRepository>();
        var skill = new SysAiSkillPackage { Id = 501, Name = "demo", Version = 1 };
        skillPackageRepository.GetAsync(501, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(skill));

        var validator = new AiAgentPublishValidator(agents, prompts, models, mcp,
            skillPackageRepository: skillPackageRepository,
            skillStore: skillStore,
            toolGrantProvider: grantProvider);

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
}