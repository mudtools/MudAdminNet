using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 会签/票签阈值（对应源 CooperateType 判定 + TaskServiceImpl.cooperate 的比例与人数公式）。
/// nodeRatio：0=或签、100=会签、0~100=票签通过率、passCount=N / rejectCount=N=票签固定人数。
/// </summary>
public class WorkflowCooperateTests
{
    [Theory]
    [InlineData(null, WorkflowCooperateMode.OrSign)]
    [InlineData("", WorkflowCooperateMode.OrSign)]
    [InlineData("0", WorkflowCooperateMode.OrSign)]
    [InlineData("100", WorkflowCooperateMode.Countersign)]
    [InlineData("50", WorkflowCooperateMode.VoteSignPassRatio)]
    [InlineData("passCount=2", WorkflowCooperateMode.VoteSignPassCount)]
    [InlineData("rejectCount=3", WorkflowCooperateMode.VoteSignRejectCount)]
    [InlineData("spel@@#passNum > 1", WorkflowCooperateMode.Expression)]
    [InlineData("default@@#passNum > 1", WorkflowCooperateMode.Expression)]
    public void 解析办理模式(string? nodeRatio, WorkflowCooperateMode expected)
        => Assert.Equal(expected, WorkflowCooperate.Parse(nodeRatio));

    [Fact]
    public void 顺签后缀应被识别并剥离()
    {
        Assert.True(WorkflowCooperate.IsSequence("100@sequence"));
        Assert.Equal(WorkflowCooperateMode.Countersign, WorkflowCooperate.Parse("100@sequence"));

        var sequence = WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Countersign, "100@sequence", true, 2, 0, 1);
        Assert.True(sequence);
    }

    [Fact]
    public void 或签_任一人通过即结束()
        => Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.OrSign, "0", true, 0, 0, 5));

    [Fact]
    public void 会签_未全部通过时保留任务()
        => Assert.False(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Countersign, "100", true, 0, 0, 3));

    [Fact]
    public void 会签_最后一人通过时结束()
        => Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Countersign, "100", true, 2, 0, 1));

    [Fact]
    public void 会签_任一人驳回即结束()
        => Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Countersign, "100", false, 0, 0, 3));

    [Fact]
    public void 票签通过率_达到比例即结束()
        => Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignPassRatio, "50", true, 0, 0, 2));

    [Fact]
    public void 票签通过率_未达比例不结束()
        => Assert.False(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignPassRatio, "60", true, 0, 0, 2));

    [Fact]
    public void 票签通过率_驳回率超过反向阈值即结束()
    {
        // 配置通过率 40，驳回率 60：两人中一人驳回 → 驳回率 50 未超过 60
        Assert.False(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignPassRatio, "40", false, 0, 0, 2));
        // 配置通过率 30，驳回率 70：三人中两人驳回 → 66.67 未超过 70，仍未结束
        Assert.False(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignPassRatio, "30", false, 1, 0, 2));
        // 配置通过率 20，驳回率 80：两人中一人驳回 → 50 未超过 80
        Assert.False(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignPassRatio, "20", false, 0, 0, 2));
        // 配置通过率 90，驳回率 10：两人中一人驳回 → 50 超过 10，结束
        Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignPassRatio, "90", false, 0, 0, 2));
    }

    [Fact]
    public void 票签固定通过人数()
    {
        Assert.False(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignPassCount, "passCount=2", true, 0, 0, 3));
        Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignPassCount, "passCount=2", true, 1, 0, 2));
    }

    [Fact]
    public void 票签固定驳回人数()
    {
        Assert.False(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignRejectCount, "rejectCount=2", false, 0, 0, 3));
        Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignRejectCount, "rejectCount=2", false, 0, 1, 2));
        // 通过人数超过 allNum - rejectCount 也结束
        Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.VoteSignRejectCount, "rejectCount=2", true, 1, 0, 2));
    }

    [Theory]
    [InlineData("passCount=2", 2)]
    [InlineData("rejectCount=3", 3)]
    [InlineData("passCount=2@sequence", 2)]
    public void 解析固定人数(string nodeRatio, int expected)
    {
        Assert.True(WorkflowCooperate.TryParseCount(nodeRatio, out var count));
        Assert.Equal(expected, count);
    }

    [Fact]
    public void 解析固定人数_格式错误返回false()
        => Assert.False(WorkflowCooperate.TryParseCount("passCount", out _));

    [Fact]
    public void 票签表达式_应剥离前缀与包裹()
    {
        Assert.Equal("flag == 5", WorkflowCooperate.ExtractExpression("default@@${flag == 5}"));
        Assert.Equal("#a > 1", WorkflowCooperate.ExtractExpression("spel@@#a > 1"));
        Assert.Equal("100", WorkflowCooperate.ExtractExpression("100"));
    }

    [Fact]
    public void 票签表达式_按人数变量求值()
    {
        // 源端注入 passNum/rejectNum/todoNum/allNum/skipType
        Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Expression,
            "default@@${passNum >= 1 && isPass}", true, 1, 0, 2));
        Assert.False(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Expression,
            "default@@${passNum >= 1}", true, 0, 0, 2));
        Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Expression,
            "spel@@#rejectNum >= 1", false, 0, 1, 2));
        Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Expression,
            "spel@@#allNum >= 3 && #todoNum >= 2", true, 0, 0, 3));
    }

    [Fact]
    public void 票签表达式_支持流程变量参与()
    {
        var variables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["amount"] = 500 };

        Assert.True(WorkflowCooperate.ShouldFinish(WorkflowCooperateMode.Expression,
            "default@@${amount > 100 && passNum >= 0}", true, 0, 0, 2, variables));
    }

    [Fact]
    public void 票签表达式_Bean调用应经注册表求值()
    {
        var resolver = new WorkflowSpelBeanResolver([new VoteBean()]);

        Assert.True(WorkflowCooperate.ShouldFinish(
            WorkflowCooperateMode.Expression, "spel@@#{@vote.pass(#passNum, #todoNum)}", true, 1, 0, 2,
            null, resolver));

        var ex = Assert.Throws<DomainException>(() => WorkflowCooperate.ShouldFinish(
            WorkflowCooperateMode.Expression, "spel@@#{@missing.eval()}", true, 0, 0, 2, null, resolver));
        Assert.Contains("未注册", ex.Message);
    }

    /// <summary>SpEL 按实例反射调用的票签契约，实现方法必须保持实例语义。</summary>
    private interface IVoteBean
    {
        bool Pass(int passNum, int todoNum);
    }

    /// <summary>票签表达式演示 Bean：通过人数达到待办人数即结束</summary>
    private sealed class VoteBean : IWorkflowSpelBean, IVoteBean
    {
        public string Name => "vote";

        public bool Pass(int passNum, int todoNum) => passNum + 1 >= todoNum;
    }
}
