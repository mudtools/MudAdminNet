using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Automation;

namespace MudAdmin.UnitTests.Ai.Automation;

/// <summary>
/// 任务策略应用层校验：Schema 只覆盖类型与数值区间，长度 / 条数约束由这里兜底，
/// 避免超长提示词与超大白名单进入运行态。
/// </summary>
public sealed class AiAgentRunTaskValidatorTests
{
    private static AiAgentRunTaskOptions Valid() => new(
        AgentId: 7,
        TaskPrompt: "每日汇总待办并推送",
        RunIdentity: "creator",
        MaxTurns: 10,
        BudgetTokens: 5_000,
        TimeoutSeconds: 300,
        WriteToolWhitelist: ["propose_document"],
        RecipientUserIds: [1, 2],
        RetryOnFailure: false);

    [Fact]
    public void 合法策略通过校验()
    {
        Assert.True(AiAgentRunTaskValidator.Validate(Valid(), out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 缺少智能体被拒(long agentId)
    {
        var task = Valid() with { AgentId = agentId };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("智能体", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void 空提示词被拒(string prompt)
    {
        var task = Valid() with { TaskPrompt = prompt };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("提示词", error, StringComparison.Ordinal);
    }

    [Fact]
    public void 超长提示词被拒()
    {
        var task = Valid() with { TaskPrompt = new string('任', AiAgentRunTaskOptions.MaxTaskPromptChars + 1) };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("超长", error, StringComparison.Ordinal);
    }

    [Fact]
    public void 边界长度提示词可通过()
    {
        var task = Valid() with { TaskPrompt = new string('任', AiAgentRunTaskOptions.MaxTaskPromptChars) };

        Assert.True(AiAgentRunTaskValidator.Validate(task, out _));
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("SYSTEMX")]
    public void 未知身份模式被拒(string identity)
    {
        var task = Valid() with { RunIdentity = identity };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("身份", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public void 越界轮次上限被拒(int maxTurns)
    {
        var task = Valid() with { MaxTurns = maxTurns };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out _));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(3601)]
    public void 越界墙钟超时被拒(int timeoutSeconds)
    {
        var task = Valid() with { TimeoutSeconds = timeoutSeconds };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out _));
    }

    [Fact]
    public void 负数token预算被拒()
    {
        var task = Valid() with { BudgetTokens = -1 };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out _));
    }

    [Fact]
    public void 白名单超限被拒()
    {
        var task = Valid() with
        {
            WriteToolWhitelist = Enumerable.Repeat("tool", AiAgentRunTaskOptions.MaxWriteToolWhitelist + 1).ToArray()
        };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("白名单", error, StringComparison.Ordinal);
    }

    [Fact]
    public void 接收人超限被拒()
    {
        var task = Valid() with
        {
            RecipientUserIds = Enumerable.Range(1, AiAgentRunTaskOptions.MaxRecipientUserIds + 1)
                .Select(id => (long)id).ToArray()
        };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("接收人", error, StringComparison.Ordinal);
    }

    [Fact]
    public void 白名单空白项被拒()
    {
        var task = Valid() with { WriteToolWhitelist = ["propose_document", " "] };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("白名单", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 非法接收人被拒(long userId)
    {
        var task = Valid() with { RecipientUserIds = [userId] };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("接收人", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 非法续跑来源被拒(long resumeRunId)
    {
        var task = Valid() with { ResumeRunId = resumeRunId };

        Assert.False(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Contains("resumeRunId", error, StringComparison.Ordinal);
    }

    [Fact]
    public void 合法续跑来源通过()
    {
        var task = Valid() with { ResumeRunId = 9 };

        Assert.True(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Null(error);
    }

    [Fact]
    public void 可选字段缺省时按默认策略通过()
    {
        var task = new AiAgentRunTaskOptions(7, "只做只读巡检");

        Assert.True(AiAgentRunTaskValidator.Validate(task, out var error));
        Assert.Null(error);
    }
}
