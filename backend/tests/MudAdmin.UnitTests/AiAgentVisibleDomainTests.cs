using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests;

/// <summary>
/// 智能体适用端（docs/ai-dialog-multiclient-enhancement-plan.md D2）：
/// 规范化保证"同集合只有一种落库形态"；空值回落 admin 而不是"全部可见"，
/// 避免新建智能体在治理侧配置完成前意外暴露给业务端。
/// </summary>
public class AiAgentVisibleDomainTests
{
    [Theory]
    [InlineData(null, "admin")]
    [InlineData("", "admin")]
    [InlineData("   ", "admin")]
    [InlineData("biz", "biz")]
    [InlineData("BIZ , app", "biz,app")]
    [InlineData("app,admin,biz", "admin,biz,app")]
    [InlineData("biz;admin;biz", "admin,biz")]
    public void 适用端规范化应去重排序并在空值回落管理端(string? input, string expected)
        => Assert.Equal(expected, SysAiAgent.NormalizeVisibleDomains(input));

    [Theory]
    [InlineData("pc")]
    [InlineData("admin,web")]
    [InlineData("biz，app")]
    public void 未知适用端必须拒绝(string input)
        => Assert.Throws<DomainException>(() => SysAiAgent.NormalizeVisibleDomains(input));

    [Fact]
    public void 新建资产默认只在管理端可见()
    {
        var agent = SysAiAgent.Create("demo-agent", "演示", null, null);

        Assert.Equal(SysAiAgent.DefaultVisibleDomains, agent.VisibleDomains);
        Assert.True(agent.AllowsDomain("admin"));
        Assert.False(agent.AllowsDomain("biz"));
        Assert.False(agent.AllowsDomain("app"));
        // 无法判定域时按管理端口径，绝不视为"全部可见"
        Assert.True(agent.AllowsDomain(null));
    }

    [Fact]
    public void 更新适用端为null表示不变更且空串回落默认()
    {
        var agent = SysAiAgent.Create("demo-agent", "演示", null, null, visibleDomains: "biz,app");

        agent.UpdateVisibleDomains(null);
        Assert.Equal("biz,app", agent.VisibleDomains);

        agent.UpdateVisibleDomains(string.Empty);
        Assert.Equal(SysAiAgent.DefaultVisibleDomains, agent.VisibleDomains);
    }

    [Fact]
    public void 三端可见集合应逐端判定()
    {
        var agent = SysAiAgent.Create("demo-agent", "演示", null, null, visibleDomains: "admin,biz,app");

        Assert.True(agent.AllowsDomain("admin"));
        Assert.True(agent.AllowsDomain("biz"));
        Assert.True(agent.AllowsDomain("app"));
        Assert.True(agent.AllowsDomain(" BIZ "));
    }

    [Fact]
    public void 已发布快照的可见端为空时按不可见处理()
    {
        var published = new AiPublishedAgent(1, 2, "demo-agent", "演示", null, 1, "hash",
            new AiAgentSnapshot("single", "chat-main",
                new AiAgentPromptSnapshot("system.assistant", 1, "提示"),
                new AiAgentModelParameters(),
                new AiAgentKnowledgeConfig(),
                new AiAgentSkillsConfig(),
                new AiAgentOrchestrationConfig(),
                new AiAgentBasicConfig()), []);

        Assert.False(published.IsVisibleIn("biz"));
        Assert.False(published.IsVisibleIn("admin"));
    }
}
