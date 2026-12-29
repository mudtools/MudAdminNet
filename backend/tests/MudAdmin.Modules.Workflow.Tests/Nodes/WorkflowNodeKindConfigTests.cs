using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>节点种类与自动化配置解析（node.ext 的 NodeKindEnum / AutomationEnum）。</summary>
public class WorkflowNodeKindConfigTests
{
    private static FlowNode Node(string? ext = null)
        => new() { NodeCode = "n1", NodeName = "节点1", NodeType = WorkflowNodeType.Between, Ext = ext };

    private static string Ext(params (string Code, string Value)[] items)
        => JsonSerializer.Serialize(items.Select(item => new { code = item.Code, value = item.Value }));

    [Fact]
    public void 未配置扩展属性时按审批人处理()
        => Assert.True(WorkflowNodeKindConfig.Parse(Node()).IsApproval);

    [Theory]
    [InlineData("cc", true, false, false)]
    [InlineData("CC", true, false, false)]
    [InlineData("recipient", false, true, false)]
    [InlineData("automation", false, false, true)]
    [InlineData("approval", false, false, false)]
    [InlineData("something-else", false, false, false)]
    public void 解析节点种类(string value, bool isCc, bool isRecipient, bool isAutomation)
    {
        var node = Node(Ext(("NodeKindEnum", value)));

        var kind = WorkflowNodeKindConfig.Parse(node);

        Assert.Equal(isCc, kind.IsCc);
        Assert.Equal(isRecipient, kind.IsRecipient);
        Assert.Equal(isAutomation, kind.IsAutomation);
    }

    [Fact]
    public void 解析三类自动化动作()
    {
        var actions = JsonSerializer.Serialize(new object[]
        {
            new { type = "http", method = "POST", url = "https://example.com/hook", body = "{}" },
            new { type = "variable", key = "flag", value = "1" },
            new { type = "message", userIds = "1,2", content = "hi" }
        });
        var node = Node(Ext(("NodeKindEnum", "automation"), ("AutomationEnum", actions)));

        var parsed = WorkflowAutomationConfig.Parse(node);

        Assert.Equal(3, parsed.Count);
        Assert.Equal("https://example.com/hook", parsed[0].Url);
        Assert.Equal("flag", parsed[1].Key);
        Assert.Equal("hi", parsed[2].Content);
    }

    [Fact]
    public void 未配置自动化动作返回空列表()
        => Assert.Empty(WorkflowAutomationConfig.Parse(Node()));

    [Fact]
    public void 非法JSON应拒绝()
    {
        var node = Node(Ext(("AutomationEnum", "not-json")));

        var ex = Assert.Throws<DomainException>(() => WorkflowAutomationConfig.Parse(node));
        Assert.Contains("不是合法 JSON", ex.Message);
    }

    [Theory]
    [InlineData("[{\"type\":\"http\"}]", "缺少 url")]
    [InlineData("[{\"type\":\"variable\"}]", "缺少 key")]
    [InlineData("[{\"type\":\"message\"}]", "缺少 content")]
    [InlineData("[{\"type\":\"script\"}]", "不支持")]
    public void 自动化动作必填校验(string actions, string message)
    {
        var node = Node(Ext(("AutomationEnum", actions)));

        var ex = Assert.Throws<DomainException>(() => WorkflowAutomationConfig.Parse(node));
        Assert.Contains(message, ex.Message);
    }
}
