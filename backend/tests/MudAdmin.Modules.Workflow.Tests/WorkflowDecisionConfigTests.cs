using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>规则集节点配置：ext 解析、首条命中与 else 兜底、赋值求值、保存期静态校验</summary>
public sealed class WorkflowDecisionConfigTests
{
    private const string RulesJson = "[{\"when\":\"#{amount > 1000}\",\"target\":\"vip\","
                                     + "\"then\":[{\"variable\":\"level\",\"expression\":\"'vip'\"},"
                                     + "{\"variable\":\"total\",\"expression\":\"#{amount * 2}\"}]},"
                                     + "{\"when\":\"#{amount > 500}\",\"target\":\"normal\","
                                     + "\"then\":[{\"variable\":\"level\",\"expression\":\"'normal'\"}]},"
                                     + "{\"when\":\"\",\"target\":\"low\",\"then\":[{\"variable\":\"level\",\"expression\":\"'low'\"}]}]";

    private static FlowNode Node(string? ext) => new()
    {
        Id = 1,
        DefinitionId = 1,
        NodeType = WorkflowNodeType.Between,
        NodeCode = "decide",
        NodeName = "金额分级",
        Ext = ext
    };

    private static string Ext(string rules)
        => "[{\"code\":\"NodeKindEnum\",\"value\":\"decision\"},"
           + "{\"code\":\"DecisionEnum\",\"value\":" + System.Text.Json.JsonSerializer.Serialize(rules) + "}]";

    private static Dictionary<string, object?> Variables(decimal amount)
        => new(StringComparer.OrdinalIgnoreCase) { ["amount"] = amount };

    [Fact]
    public void 非规则集节点解析为空()
    {
        Assert.Null(WorkflowDecisionConfig.Parse(Node(null)));
        Assert.Null(WorkflowDecisionConfig.Parse(Node("[{\"code\":\"NodeKindEnum\",\"value\":\"cc\"}]")));
    }

    [Fact]
    public void 首条命中规则生效并写变量()
    {
        var config = WorkflowDecisionConfig.Parse(Node(Ext(RulesJson)))!.Value;
        var variables = Variables(2000);

        var rule = config.Match(variables);
        WorkflowDecisionConfig.ApplyAssignments(rule, variables);

        Assert.Equal("vip", rule.Target);
        Assert.Equal("vip", variables["level"]);
        Assert.Equal(4000m, variables["total"]);
    }

    [Fact]
    public void 无命中走else()
    {
        var config = WorkflowDecisionConfig.Parse(Node(Ext(RulesJson)))!.Value;
        var variables = Variables(10);

        var rule = config.Match(variables);

        Assert.True(rule.IsElse);
        Assert.Equal("low", rule.Target);
    }

    [Fact]
    public void 缺少else_运行期无命中应拒绝()
    {
        var config = new WorkflowDecisionConfig([new WorkflowDecisionRule("#{amount > 1000}", "vip", [])]);

        var ex = Assert.Throws<DomainException>(() => config.Match(Variables(10)));
        Assert.Contains("未命中任何规则", ex.Message);
    }

    [Fact]
    public void 校验通过()
        => WorkflowDecisionConfig.Parse(Node(Ext(RulesJson)))!.Value.Validate("金额分级");

    [Theory]
    [InlineData("[{\"when\":\"#{amount > 1}\",\"target\":\"a\"}]", "至少需要一条条件规则与一条 else 规则")]
    [InlineData("[{\"when\":\"#{amount > 1}\",\"target\":\"a\"},{\"when\":\"#{amount > 2}\",\"target\":\"b\"}]", "必须配置 else 规则")]
    [InlineData("[{\"when\":\"\",\"target\":\"a\"},{\"when\":\"#{amount > 1}\",\"target\":\"b\"}]", "else 规则必须位于最后")]
    [InlineData("[{\"when\":\"#{amount > 1}\",\"target\":\"a\"},{\"when\":\"\",\"target\":\"a\"}]", "重复出现")]
    [InlineData("[{\"when\":\"#{amount > 1}\"},{\"when\":\"\",\"target\":\"a\"}]", "未配置目标节点")]
    [InlineData("[{\"when\":\"#{amount >}\",\"target\":\"a\"},{\"when\":\"\",\"target\":\"b\"}]", "条件校验失败")]
    [InlineData("[{\"when\":\"#{amount > 1}\",\"target\":\"a\",\"then\":[{\"variable\":\"\",\"expression\":\"1\"}]},{\"when\":\"\",\"target\":\"b\"}]", "缺少变量名")]
    [InlineData("[{\"when\":\"#{amount > 1}\",\"target\":\"a\",\"then\":[{\"variable\":\"x\",\"expression\":\"#{amount *}\"}]},{\"when\":\"\",\"target\":\"b\"}]", "赋值[x]校验失败")]
    [InlineData("not-json", "规则格式无效")]
    [InlineData("", "未配置规则")]
    public void 非法规则在保存期被拒绝(string rules, string message)
    {
        var config = rules == ""
            ? Node("[{\"code\":\"NodeKindEnum\",\"value\":\"decision\"}]")
            : Node(Ext(rules));

        var ex = Assert.Throws<DomainException>(() => WorkflowDecisionConfig.Parse(config)!.Value.Validate("金额分级"));
        Assert.Contains(message, ex.Message);
    }
}
