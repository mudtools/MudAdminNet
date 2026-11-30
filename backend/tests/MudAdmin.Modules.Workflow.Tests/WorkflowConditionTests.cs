using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 跳转条件求值（对应源 warm-flow condition/*Strategy 的 DSL 与 ExpressionUtil.evalCondition）。
/// DSL 形式：<c>&lt;type&gt;@@&lt;变量&gt;|&lt;值&gt;</c>。
/// </summary>
public class WorkflowConditionTests
{
    private static Dictionary<string, object?> Variables() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["leaveDays"] = 5,
        ["leaveType"] = "事假",
        ["approved"] = true,
        ["amount"] = 120.5m,
        ["remark"] = "家中有事"
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void 空条件应视为通过(string? condition)
        => Assert.True(WorkflowCondition.Evaluate(condition, Variables()));

    [Fact]
    public void 等于_应按原文比较()
    {
        Assert.True(WorkflowCondition.Evaluate("eq@@leaveType|事假", Variables()));
        Assert.False(WorkflowCondition.Evaluate("eq@@leaveType|年假", Variables()));
    }

    [Fact]
    public void 不等于()
    {
        Assert.True(WorkflowCondition.Evaluate("ne@@leaveType|年假", Variables()));
        Assert.False(WorkflowCondition.Evaluate("ne@@leaveType|事假", Variables()));
    }

    [Theory]
    [InlineData("gt@@leaveDays|2", true)]
    [InlineData("gt@@leaveDays|5", false)]
    [InlineData("ge@@leaveDays|5", true)]
    [InlineData("lt@@leaveDays|5", false)]
    [InlineData("le@@leaveDays|5", true)]
    [InlineData("gt@@amount|120", true)]
    public void 数值比较(string condition, bool expected)
        => Assert.Equal(expected, WorkflowCondition.Evaluate(condition, Variables()));

    [Fact]
    public void 数值比较_旧模式右值无法解析时不命中()
    {
        Assert.False(WorkflowCondition.Evaluate("gt@@leaveDays|abc", Variables()));
    }

    [Fact]
    public void formData路径_支持对象成员数组下标与类型化比较()
    {
        var variables = FormDataVariables();
        Assert.True(WorkflowCondition.Evaluate("eq@@formData.details.amount|10", variables));
        Assert.True(WorkflowCondition.Evaluate("gt@@formData.items[0].amount|15", variables));
        Assert.True(WorkflowCondition.Evaluate("eq@@formData.details.approved|true", variables));
        Assert.True(WorkflowCondition.Evaluate("gt@@formData.details.day|2026-01-01", variables));
        Assert.True(WorkflowCondition.Evaluate("like@@formData.details.note|请假", variables));
        Assert.True(WorkflowCondition.EvaluateExpression("formData.details.amount >= 10", variables));
        Assert.Equal(20m, WorkflowCondition.EvaluateTemplate("${formData.items[0].amount}", variables));
    }

    [Fact]
    public void formData路径_缺失字段返回false_结构损坏拒绝文本化比较()
    {
        var variables = FormDataVariables();
        Assert.False(WorkflowCondition.Evaluate("eq@@formData.details.missing|x", variables));
        Assert.False(WorkflowCondition.Evaluate("eq@@formData.items[9].amount|1", variables));
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("eq@@formData.details|10", variables));
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("eq@@formData.tags|a,b", variables));
    }

    [Fact]
    public void formData路径_布尔数字日期类型损坏应拒绝()
    {
        var variables = FormDataVariables();
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("gt@@formData.details.approved|1", variables));
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("eq@@formData.details.amount|abc", variables));
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("gt@@formData.details.day|not-a-date", variables));
    }

    private static Dictionary<string, object?> FormDataVariables() => new(StringComparer.Ordinal)
    {
        ["formData"] = new Dictionary<string, object?>
        {
            ["details"] = new Dictionary<string, object?>
            {
                ["amount"] = 10m,
                ["approved"] = true,
                ["day"] = "2026-02-01",
                ["note"] = "家庭请假"
            },
            ["items"] = new List<object?> { new Dictionary<string, object?> { ["amount"] = 20m } },
            ["tags"] = new[] { "a", "b" }
        }
    };

    [Fact]
    public void 包含与不包含()
    {
        Assert.True(WorkflowCondition.Evaluate("like@@remark|家中", Variables()));
        Assert.True(WorkflowCondition.Evaluate("notLike@@remark|出差", Variables()));
        Assert.False(WorkflowCondition.Evaluate("like@@remark|出差", Variables()));
    }

    [Fact]
    public void 变量缺失应返回false()
        => Assert.False(WorkflowCondition.Evaluate("gt@@missing|1", Variables()));

    [Fact]
    public void 未知类型应拒绝()
    {
        var ex = Assert.Throws<DomainException>(() => WorkflowCondition.Evaluate("between@@leaveDays|1", Variables()));
        Assert.Contains("不支持的条件表达式类型", ex.Message);
    }

    [Theory]
    [InlineData("spel@@#leaveDays > 2", true)]
    [InlineData("spel@@#leaveDays > 10", false)]
    [InlineData("default@@#leaveDays >= 5 && #approved == true", true)]
    [InlineData("snel@@#leaveType == '事假'", true)]
    [InlineData("snel@@#leaveType == \"年假\"", false)]
    [InlineData("spel@@!(#leaveDays > 10)", true)]
    [InlineData("spel@@(#leaveDays > 2 && #approved) || #amount > 200", true)]
    public void 表达式求值(string condition, bool expected)
        => Assert.Equal(expected, WorkflowCondition.Evaluate(condition, Variables()));

    [Fact]
    public void 无类型前缀按表达式处理()
        => Assert.True(WorkflowCondition.Evaluate("#leaveDays > 1", Variables()));

    [Fact]
    public void 表达式数值比较两侧非数字应拒绝()
    {
        var ex = Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("spel@@#leaveType > 1", Variables()));
        Assert.Contains("必须为数字", ex.Message);
    }

    [Fact]
    public void DSL格式错误应拒绝()
    {
        var ex = Assert.Throws<DomainException>(() => WorkflowCondition.Evaluate("eq@@leaveType", Variables()));
        Assert.Contains("变量|值", ex.Message);
    }

    [Fact]
    public void 逻辑或应短路_左侧为真时不求值右侧()
    {
        // 右侧的 Bean 未注册：短路生效时不应抛异常（与 SpEL 语义对齐）
        Assert.True(WorkflowCondition.EvaluateExpression(
            "#approved == true || #{@missing.eval()}", Variables(), new WorkflowSpelBeanResolver([])));
    }

    [Fact]
    public void 逻辑与应短路_左侧为假时不求值右侧()
    {
        Assert.False(WorkflowCondition.EvaluateExpression(
            "#approved == false && #{@missing.eval()}", Variables(), new WorkflowSpelBeanResolver([])));
    }

    [Fact]
    public void 右侧真正需要求值时仍应报错()
    {
        var ex = Assert.Throws<DomainException>(() => WorkflowCondition.EvaluateExpression(
            "#approved == false || #{@missing.eval()}", Variables(), new WorkflowSpelBeanResolver([])));
        Assert.Contains("未注册", ex.Message);
    }

    [Fact]
    public void 保存期校验_不支持的语法应拒绝()
    {
        var ex = Assert.Throws<DomainException>(() => WorkflowCondition.ValidateExpression("#a?.b > 1"));
        Assert.Contains("无法识别", ex.Message);

        var trailing = Assert.Throws<DomainException>(() => WorkflowCondition.ValidateExpression("#a > 1 2"));
        Assert.Contains("多余内容", trailing.Message);
    }

    [Fact]
    public void 保存期校验_合法语法与Bean调用应通过()
    {
        WorkflowCondition.Validate("le@@leaveDays|2");
        WorkflowCondition.Validate("spel@@#{@rule.pass(#passNum, #todoNum)} && #allNum >= 3");
        WorkflowCondition.ValidateExpression("(#a > 1 || #b == 'x') && !#c");
    }

    [Fact]
    public void 表达式支持算术运算()
    {
        Assert.True(WorkflowCondition.EvaluateExpression("#{leaveDays * 2 + 1} > 10", Variables()));
        Assert.True(WorkflowCondition.EvaluateExpression("#{amount - 20.5} == 100", Variables()));
        Assert.True(WorkflowCondition.EvaluateExpression("#{(leaveDays + 1) % 3} == 0", Variables()));
        Assert.True(WorkflowCondition.EvaluateExpression("leaveDays > 2 + 1", Variables()));
    }

    [Fact]
    public void 表达式支持字符串函数()
    {
        Assert.True(WorkflowCondition.EvaluateExpression("length(remark) == 4", Variables()));
        Assert.True(WorkflowCondition.EvaluateExpression("concat(remark, '-x') == '家中有事-x'", Variables()));
        Assert.True(WorkflowCondition.EvaluateExpression("upper('abc') == 'ABC'", Variables()));
        Assert.True(WorkflowCondition.EvaluateExpression("trim(' 事假 ') == '事假'", Variables()));
    }

    [Fact]
    public void 表达式非法算术与未知函数应拒绝()
    {
        Assert.Throws<DomainException>(() => WorkflowCondition.EvaluateExpression("#{amount / 0} > 1", Variables()));
        Assert.Throws<DomainException>(() => WorkflowCondition.EvaluateExpression("now() == 1", Variables()));
        Assert.Throws<DomainException>(() => WorkflowCondition.ValidateExpression("#{amount *}"));
    }

    [Fact]
    public void 表达式支持公式函数()
    {
        Assert.Equal(123.46m, WorkflowCondition.EvaluateValue("round(123.456, 2)", Variables()));
        Assert.Equal(3.01m, WorkflowCondition.EvaluateValue("round(amount / 40, 2)", Variables()));
        Assert.Equal(5m, WorkflowCondition.EvaluateValue("abs(-5)", Variables()));
        Assert.Equal(2m, WorkflowCondition.EvaluateValue("min(3, 5, 2)", Variables()));
        Assert.Equal(5m, WorkflowCondition.EvaluateValue("max(3, 5, 2)", Variables()));
        Assert.Equal(6m, WorkflowCondition.EvaluateValue("sum(1, 2, 3)", Variables()));
        Assert.Equal(10m, WorkflowCondition.EvaluateValue("dateDiff('2026-01-01', '2026-01-11')", Variables()));
        Assert.Equal(24m,
            WorkflowCondition.EvaluateValue("dateDiff('2026-01-01', '2026-01-02', 'hour')", Variables()));
        Assert.Equal("家中有事-事假",
            WorkflowCondition.EvaluateValue("concat(remark, '-', leaveType)", Variables()));
    }

    [Fact]
    public void 公式函数参数与日期单位非法应拒绝()
    {
        Assert.Throws<DomainException>(() => WorkflowCondition.ValidateExpression("round(1, 2, 3)"));
        Assert.Throws<DomainException>(() => WorkflowCondition.ValidateExpression("sum()"));
        Assert.Throws<DomainException>(() => WorkflowCondition.EvaluateValue("abs(remark)", Variables()));
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.EvaluateValue("dateDiff('2026-01-01', '2026-01-02', 'year')", Variables()));
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.EvaluateValue("dateDiff('not-a-date', '2026-01-02')", Variables()));
    }

    [Fact]
    public void 公式表达式提取变量引用()
    {
        var references = WorkflowCondition.ExtractReferences(
            "round(price * quantity, 2) + #discount + #{fee} - max(cap, 1)");

        Assert.Equal(["cap", "discount", "fee", "price", "quantity"], references.OrderBy(name => name));
    }

    [Fact]
    public void 赋值模板校验()
    {
        WorkflowCondition.ValidateTemplate("${amount}");
        WorkflowCondition.ValidateTemplate("#{amount * 2}");
        WorkflowCondition.ValidateTemplate("'固定值'");
        WorkflowCondition.ValidateTemplate("前缀-${remark}");
        Assert.Throws<DomainException>(() => WorkflowCondition.ValidateTemplate(" "));
        Assert.Throws<DomainException>(() => WorkflowCondition.ValidateTemplate("#{amount *}"));
        Assert.Throws<DomainException>(() => WorkflowCondition.ValidateTemplate("${}"));
        Assert.Throws<DomainException>(() => WorkflowCondition.ValidateTemplate("#{}"));
    }
}

/// <summary>网关分支展开（对应源 NodeServiceImpl.getNextByCheckGateway）</summary>
public class WorkflowGatewayTests
{
    private static List<FlowNode> Nodes() =>
    [
        new() { NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人" },
        new() { NodeType = WorkflowNodeType.Serial, NodeCode = "gw", NodeName = "天数网关" },
        new() { NodeType = WorkflowNodeType.Between, NodeCode = "short", NodeName = "主管审批" },
        new() { NodeType = WorkflowNodeType.Between, NodeCode = "long", NodeName = "总经理审批" },
        new() { NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
    ];

    private static List<FlowSkip> Skips() =>
    [
        new() { NowNodeCode = "gw", NextNodeCode = "short", SkipType = WorkflowSkipType.Pass, SkipCondition = "le@@leaveDays|2" },
        new() { NowNodeCode = "gw", NextNodeCode = "long", SkipType = WorkflowSkipType.Pass, SkipCondition = "gt@@leaveDays|2" },
        new() { NowNodeCode = "short", NextNodeCode = "end", SkipType = WorkflowSkipType.Pass },
        new() { NowNodeCode = "long", NextNodeCode = "end", SkipType = WorkflowSkipType.Pass }
    ];

    private static Dictionary<string, object?> Variables(int leaveDays)
        => new(StringComparer.OrdinalIgnoreCase) { ["leaveDays"] = leaveDays };

    [Fact]
    public void 互斥网关_应命中条件分支()
    {
        var gateway = Nodes().First(node => node.NodeCode == "gw");

        var result = WorkflowPath.ExpandGateway(Nodes(), Skips(), gateway, Variables(1));

        Assert.Equal(["short"], result.Select(node => node.NodeCode));
    }

    [Fact]
    public void 互斥网关_大天数走另一分支()
    {
        var gateway = Nodes().First(node => node.NodeCode == "gw");

        var result = WorkflowPath.ExpandGateway(Nodes(), Skips(), gateway, Variables(5));

        Assert.Equal(["long"], result.Select(node => node.NodeCode));
    }

    [Fact]
    public void 互斥网关_无命中且无兜底分支应拒绝()
    {
        var gateway = Nodes().First(node => node.NodeCode == "gw");

        var ex = Assert.Throws<DomainException>(() =>
            WorkflowPath.ExpandGateway(Nodes(), Skips(), gateway, new Dictionary<string, object?>()));
        Assert.Contains("未匹配到跳转条件", ex.Message);
    }

    [Fact]
    public void 互斥网关_无命中时使用空条件兜底()
    {
        var skips = Skips();
        skips.Add(new() { NowNodeCode = "gw", NextNodeCode = "long", SkipType = WorkflowSkipType.Pass });
        var gateway = Nodes().First(node => node.NodeCode == "gw");

        var result = WorkflowPath.ExpandGateway(Nodes(), skips, gateway, new Dictionary<string, object?>());

        Assert.Equal(["long"], result.Select(node => node.NodeCode));
    }

    [Fact]
    public void 互斥网关_命中条件时不应被后置默认分支覆盖()
    {
        var skips = Skips();
        skips.Add(new() { NowNodeCode = "gw", NextNodeCode = "long", SkipType = WorkflowSkipType.Pass });
        var gateway = Nodes().First(node => node.NodeCode == "gw");

        var result = WorkflowPath.ExpandGateway(Nodes(), skips, gateway, Variables(1));

        Assert.Equal(["short"], result.Select(node => node.NodeCode));
    }

    [Fact]
    public void 互斥网关_前进展开不得采用退回跳转线()
    {
        var skips = new List<FlowSkip>
        {
            new() { NowNodeCode = "gw", NextNodeCode = "short", SkipType = WorkflowSkipType.Pass, SkipCondition = "gt@@leaveDays|10" },
            new() { NowNodeCode = "gw", NextNodeCode = "long", SkipType = WorkflowSkipType.Reject, SkipCondition = "gt@@leaveDays|2" }
        };
        var gateway = Nodes().First(node => node.NodeCode == "gw");

        var ex = Assert.Throws<DomainException>(() =>
            WorkflowPath.ExpandGateway(Nodes(), skips, gateway, Variables(5)));

        Assert.Contains("未匹配到跳转条件", ex.Message);
    }

    [Fact]
    public void 非网关节点直接返回自身()
    {
        var apply = Nodes().First(node => node.NodeCode == "apply");

        var result = WorkflowPath.ExpandGateway(Nodes(), Skips(), apply, Variables(1));

        Assert.Equal(["apply"], result.Select(node => node.NodeCode));
    }

    [Fact]
    public void 并行网关应展开全部分支()
    {
        var nodes = Nodes();
        nodes[1] = new FlowNode { NodeType = WorkflowNodeType.Parallel, NodeCode = "gw", NodeName = "并行网关" };

        var result = WorkflowPath.ExpandGateway(nodes, Skips(), nodes[1], Variables(1));

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void 包容网关应只展开命中分支()
    {
        var nodes = Nodes();
        nodes[1] = new FlowNode { NodeType = WorkflowNodeType.Inclusive, NodeCode = "gw", NodeName = "包容网关" };

        var result = WorkflowPath.ExpandGateway(nodes, Skips(), nodes[1], Variables(5));

        Assert.Equal(["long"], result.Select(node => node.NodeCode));
    }
}
