using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>子流程节点配置：ext 解析、映射方向、配置校验（保存期与运行期共用）</summary>
public sealed class WorkflowSubProcessConfigTests
{
    private static FlowNode Node(string? ext) => new()
    {
        Id = 1,
        DefinitionId = 1,
        NodeType = WorkflowNodeType.Between,
        NodeCode = "sub",
        NodeName = "请假子流程",
        Ext = ext
    };

    private const string FullExt = "[{\"code\":\"NodeKindEnum\",\"value\":\"subProcess\"},"
                                   + "{\"code\":\"SubProcessCode\",\"value\":\"demo_child\"},"
                                   + "{\"code\":\"SubProcessVersionPolicy\",\"value\":\"fixed\"},"
                                   + "{\"code\":\"SubProcessVersion\",\"value\":\"3\"},"
                                   + "{\"code\":\"SubProcessInput\",\"value\":\"days=leaveDays\"},"
                                   + "{\"code\":\"SubProcessOutput\",\"value\":\"result=approved\"},"
                                   + "{\"code\":\"SubProcessCompleteRatio\",\"value\":\"0.5\"}]";

    [Fact]
    public void 非子流程节点解析为空()
    {
        Assert.Null(WorkflowSubProcessConfig.Parse(Node(null)));
        Assert.Null(WorkflowSubProcessConfig.Parse(Node("[{\"code\":\"NodeKindEnum\",\"value\":\"cc\"}]")));
    }

    [Fact]
    public void 完整配置按ext解析()
    {
        var config = WorkflowSubProcessConfig.Parse(Node(FullExt))!;
        Assert.Equal("demo_child", config.DefinitionCode);
        Assert.Equal(WorkflowSubProcessConfig.VersionPolicyFixed, config.VersionPolicy);
        Assert.Equal("3", config.Version);
        Assert.Equal("days=leaveDays", config.InputMapping);
        Assert.Equal("result=approved", config.OutputMapping);
        Assert.Equal(0.5m, config.CompleteRatio);
        config.Validate("请假子流程");
    }

    [Fact]
    public void 缺省值_最新版本与全部完成()
    {
        var config = WorkflowSubProcessConfig.Parse(
            Node("[{\"code\":\"NodeKindEnum\",\"value\":\"subprocess\"},{\"code\":\"SubProcessCode\",\"value\":\"demo_child\"}]"))!;
        Assert.Equal(WorkflowSubProcessConfig.VersionPolicyLatest, config.VersionPolicy);
        Assert.Null(config.Version);
        Assert.Equal(1m, config.CompleteRatio);
        config.Validate("请假子流程");
    }

    [Fact]
    public void 输入映射_子变量取父变量且缺失来源跳过()
    {
        var config = WorkflowSubProcessConfig.Parse(Node(FullExt))!;
        var childVariables = config.BuildInputVariables(new Dictionary<string, object?>
        {
            ["leaveDays"] = 2,
            ["unused"] = true
        });
        Assert.Equal(2, childVariables["days"]);
        Assert.False(childVariables.ContainsKey("leaveDays"));
    }

    [Fact]
    public void 输出映射_父变量取子变量且缺失来源跳过()
    {
        var config = WorkflowSubProcessConfig.Parse(Node(FullExt))!;
        var parentVariables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["keep"] = 1 };
        config.ApplyOutput(parentVariables, new Dictionary<string, object?>
        {
            ["approved"] = "yes",
            ["other"] = "ignored"
        });
        Assert.Equal("yes", parentVariables["result"]);
        Assert.Equal(1, parentVariables["keep"]);
        Assert.False(parentVariables.ContainsKey("other"));
    }

    [Theory]
    [InlineData("[{\"code\":\"NodeKindEnum\",\"value\":\"subProcess\"}]", "必须配置子流程编码")]
    [InlineData("[{\"code\":\"NodeKindEnum\",\"value\":\"subProcess\"},{\"code\":\"SubProcessCode\",\"value\":\"c\"},{\"code\":\"SubProcessVersionPolicy\",\"value\":\"newest\"}]", "版本策略")]
    [InlineData("[{\"code\":\"NodeKindEnum\",\"value\":\"subProcess\"},{\"code\":\"SubProcessCode\",\"value\":\"c\"},{\"code\":\"SubProcessVersionPolicy\",\"value\":\"fixed\"}]", "必须填写版本号")]
    [InlineData("[{\"code\":\"NodeKindEnum\",\"value\":\"subProcess\"},{\"code\":\"SubProcessCode\",\"value\":\"c\"},{\"code\":\"SubProcessCompleteRatio\",\"value\":\"0\"}]", "完成比例")]
    [InlineData("[{\"code\":\"NodeKindEnum\",\"value\":\"subProcess\"},{\"code\":\"SubProcessCode\",\"value\":\"c\"},{\"code\":\"SubProcessInput\",\"value\":\"bad\"}]", "格式错误")]
    public void 非法配置在校验期被拒绝(string ext, string expected)
    {
        var config = WorkflowSubProcessConfig.Parse(Node(ext))!;
        var ex = Assert.Throws<DomainException>(() => config.Validate("请假子流程"));
        Assert.Contains(expected, ex.Message);
        Assert.Contains("请假子流程", ex.Message);
    }
}
