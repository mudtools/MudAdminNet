using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application.Spel;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>设计态模拟运行：路径、分支、抄送穿透与办理人降级。</summary>
public class WorkflowSimulationTests
{
    private static FlowNode Node(int type, string code, string? name = null, string? flag = null, string? ext = null)
        => new() { NodeType = type, NodeCode = code, NodeName = name ?? code, PermissionFlag = flag, Ext = ext };

    private static FlowSkip Skip(string now, string next, string? condition = null)
        => new() { NowNodeCode = now, NextNodeCode = next, SkipType = WorkflowSkipType.Pass, SkipCondition = condition };

    private static SimulateFlowDefinitionQueryHandler Handler(List<FlowNode> nodes, List<FlowSkip> skips,
        FlowFormVersionRecord? version = null)
    {
        var definitions = Substitute.For<IFlowDefinitionRepository>();
        definitions.GetAsync(1, Arg.Any<CancellationToken>())
            .Returns(new FlowDefinition { Id = 1, FlowCode = "demo", FlowName = "演示" });
        definitions.GetNodesAsync(1, Arg.Any<CancellationToken>()).Returns(nodes);
        definitions.GetSkipsAsync(1, Arg.Any<CancellationToken>()).Returns(skips);
        var forms = Substitute.For<IFlowFormRepository>();
        if (version is not null)
        {
            forms.GetVersionAsync(version.Id, Arg.Any<CancellationToken>()).Returns(version);
        }

        var directory = Substitute.For<ISystemDirectory>();
        directory.GetUserNamesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<long>>();
                return ids.ToDictionary(id => id, id => $"用户{id}");
            });

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);

        return new SimulateFlowDefinitionQueryHandler(definitions, forms,
            new WorkflowAssigneeService(directory), new WorkflowSpelBeanResolver([]), directory, currentUser);
    }

    [Fact]
    public async Task 条件命中高额分支()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start", "开始"),
            Node(WorkflowNodeType.Between, "apply", "发起人", "${initiator}"),
            Node(WorkflowNodeType.Serial, "gw", "金额分支"),
            Node(WorkflowNodeType.Between, "high", "总监", "2"),
            Node(WorkflowNodeType.End, "end", "结束")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "gw"),
            Skip("gw", "high", "gt@@amount|1000"),
            Skip("gw", "end"),
            Skip("high", "end")
        };

        var result = await Handler(nodes, skips).Handle(
            new SimulateFlowDefinitionQuery(1, new Dictionary<string, object?> { ["amount"] = 1200 }),
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains(result.Steps, step => step.NodeCode == "high" && step.Action == "approve");
        Assert.Contains(result.Steps, step => step.Action == "branch" && step.Condition == "gt@@amount|1000");
        Assert.Equal("end", result.Steps[^1].NodeCode);
    }

    [Fact]
    public async Task 抄送节点穿透并解析抄送人()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start", "开始"),
            Node(WorkflowNodeType.Between, "apply", "发起人", "${initiator}"),
            Node(WorkflowNodeType.Between, "cc1", "抄送财务", "2",
                "[{\"code\":\"NodeKindEnum\",\"value\":\"cc\"}]"),
            Node(WorkflowNodeType.End, "end", "结束")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "cc1"),
            Skip("cc1", "end")
        };

        var result = await Handler(nodes, skips).Handle(new SimulateFlowDefinitionQuery(1, null),
            CancellationToken.None);

        var cc = Assert.Single(result.Steps, step => step.NodeCode == "cc1");
        Assert.Equal("cc", cc.Action);
        Assert.Equal("用户2", cc.Approvers.Single().NickName);
        Assert.Equal("end", result.Steps[^1].NodeCode);
    }

    private const string OnlineSchema = """
        {
          "schemaVersion": 1,
          "engine": "form-create",
          "rule": [
            { "type": "inputNumber", "field": "amount", "title": "金额",
              "validate": [{ "required": true }] }
          ]
        }
        """;

    private static FlowFormVersionRecord OnlineVersion() => new()
    {
        Id = 11, FormId = 1, FormContent = OnlineSchema
    };

    [Fact]
    public async Task 真实Schema_缺失必填字段时拒绝模拟()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start", "开始"),
            Node(WorkflowNodeType.Between, "apply", "发起人", "${initiator}"),
            Node(WorkflowNodeType.End, "end", "结束")
        };
        nodes[1].FormBinding = WorkflowFormBinding.Online(1, 11).ToStorageJson();
        var skips = new List<FlowSkip> { Skip("start", "apply"), Skip("apply", "end") };

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            Handler(nodes, skips, OnlineVersion()).Handle(new SimulateFlowDefinitionQuery(1, null),
                CancellationToken.None).AsTask());

        Assert.Contains("表单数据校验失败", error.Message);
    }

    [Fact]
    public async Task 真实Schema_表单数据参与条件推演()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start", "开始"),
            Node(WorkflowNodeType.Between, "apply", "发起人", "${initiator}"),
            Node(WorkflowNodeType.Serial, "gw", "金额分支"),
            Node(WorkflowNodeType.Between, "high", "总监", "2"),
            Node(WorkflowNodeType.End, "end", "结束")
        };
        nodes[1].FormBinding = WorkflowFormBinding.Online(1, 11).ToStorageJson();
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "gw"),
            Skip("gw", "high", "gt@@formData.amount|1000"),
            Skip("gw", "end"),
            Skip("high", "end")
        };
        var variables = new Dictionary<string, object?>
        {
            ["formData"] = new Dictionary<string, object?> { ["amount"] = 1200m }
        };

        var result = await Handler(nodes, skips, OnlineVersion()).Handle(
            new SimulateFlowDefinitionQuery(1, variables), CancellationToken.None);

        Assert.Contains(result.Steps, step => step.NodeCode == "high" && step.Action == "approve");
        Assert.Equal("end", result.Steps[^1].NodeCode);
    }

    [Fact]
    public async Task 办理人解析失败降级为warning()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start", "开始"),
            Node(WorkflowNodeType.Between, "apply", "发起人", "${initiator}"),
            Node(WorkflowNodeType.Between, "audit", "审批人"),
            Node(WorkflowNodeType.End, "end", "结束")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "audit"),
            Skip("audit", "end")
        };

        var result = await Handler(nodes, skips).Handle(new SimulateFlowDefinitionQuery(1, null),
            CancellationToken.None);

        var audit = Assert.Single(result.Steps, step => step.NodeCode == "audit");
        Assert.NotNull(audit.Warning);
        Assert.Contains("未配置办理人", audit.Warning);
    }
}

/// <summary>字段级表单权限解析。</summary>
public class WorkflowFormFieldPermissionConfigTests
{
    private static FlowNode Node(string? ext) => new() { NodeCode = "n1", Ext = ext };

    [Fact]
    public void 未配置返回空字典()
        => Assert.Empty(WorkflowFormFieldPermissionConfig.Parse(Node(null)));

    [Fact]
    public void 合法配置解析为三类权限()
    {
        var node = Node("[{\"code\":\"FormFieldPermissionEnum\",\"value\":\"{\\\"amount\\\":\\\"readonly\\\",\\\"reason\\\":\\\"hidden\\\",\\\"days\\\":\\\"editable\\\"}\"}]");

        var permissions = WorkflowFormFieldPermissionConfig.Parse(node);

        Assert.Equal("readonly", permissions["amount"]);
        Assert.Equal("hidden", permissions["reason"]);
        Assert.Equal("editable", permissions["days"]);
    }

    [Fact]
    public void 非法值归一为可编辑()
    {
        var node = Node("[{\"code\":\"FormFieldPermissionEnum\",\"value\":\"{\\\"amount\\\":\\\"unknown\\\"}\"}]");

        Assert.Equal("editable", WorkflowFormFieldPermissionConfig.Parse(node)["amount"]);
    }

    [Fact]
    public void 四态解析与按模式取字段()
    {
        var node = Node(
            "[{\"code\":\"FormFieldPermissionEnum\",\"value\":\"{\\\"amount\\\":\\\"required\\\",\\\"reason\\\":\\\"hidden\\\"}\"}]");

        Assert.Equal("required", WorkflowFormFieldPermissionConfig.Parse(node)["amount"]);
        Assert.Equal(["amount"],
            WorkflowFormFieldPermissionConfig.FieldsWithMode(node, WorkflowFormFieldPermissionConfig.Required));
        Assert.Equal(["reason"],
            WorkflowFormFieldPermissionConfig.FieldsWithMode(node, WorkflowFormFieldPermissionConfig.Hidden));
    }

    [Fact]
    public void 保存校验_悬空键与非法取值被拒()
    {
        var errors = WorkflowFormFieldPermissionConfig.Validate(
            "{\"amount\":\"required\",\"missing\":\"hidden\",\"bad\":\"locked\"}", ["amount"]);

        Assert.Contains(errors, error => error.Contains("missing"));
        Assert.Contains(errors, error => error.Contains("bad"));
        Assert.DoesNotContain(errors, error => error.Contains("amount"));

        Assert.Empty(WorkflowFormFieldPermissionConfig.Validate("{\"amount\":\"readonly\"}", ["amount"]));
        Assert.NotEmpty(WorkflowFormFieldPermissionConfig.Validate("not-json", ["amount"]));
    }
}
