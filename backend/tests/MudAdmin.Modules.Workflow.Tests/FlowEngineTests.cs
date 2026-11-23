using NSubstitute;

using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>流程图路径解析（对应源 NodeService.getNextNode / getFirstBetweenNode 的裁剪语义）</summary>
public class WorkflowPathTests
{
    private static List<FlowNode> Nodes() =>
    [
        new() { NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
        new() { NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}" },
        new() { NodeType = WorkflowNodeType.Serial, NodeCode = "gw", NodeName = "金额网关" },
        new() { NodeType = WorkflowNodeType.Between, NodeCode = "audit", NodeName = "部门经理", PermissionFlag = "1" },
        new() { NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
    ];

    private static List<FlowSkip> Skips() =>
    [
        new() { NowNodeCode = "start", NextNodeCode = "apply", SkipType = WorkflowSkipType.Pass },
        new() { NowNodeCode = "apply", NextNodeCode = "gw", SkipType = WorkflowSkipType.Pass },
        new() { NowNodeCode = "apply", NextNodeCode = "apply", SkipType = WorkflowSkipType.Reject },
        new() { NowNodeCode = "gw", NextNodeCode = "audit", SkipType = WorkflowSkipType.Pass },
        new() { NowNodeCode = "audit", NextNodeCode = "end", SkipType = WorkflowSkipType.Pass },
        new() { NowNodeCode = "audit", NextNodeCode = "apply", SkipType = WorkflowSkipType.Reject }
    ];

    [Fact]
    public void 申请人节点_应为开始节点PASS的下一个节点()
        => Assert.Equal("apply", WorkflowPath.ResolveApplyNode(Nodes(), Skips()).NodeCode);

    [Fact]
    public void 下一节点_默认取PASS跳转()
        => Assert.Equal("gw", WorkflowPath.ResolveNextNode(Nodes(), Skips(), "apply", WorkflowSkipType.Pass, null).NodeCode);

    [Fact]
    public void 下一节点_指定节点优先()
        => Assert.Equal("end", WorkflowPath.ResolveNextNode(Nodes(), Skips(), "apply", WorkflowSkipType.Pass, "end").NodeCode);

    [Fact]
    public void 下一节点_目标不存在应拒绝()
    {
        var ex = Assert.Throws<DomainException>(() =>
            WorkflowPath.ResolveNextNode(Nodes(), Skips(), "apply", WorkflowSkipType.Pass, "missing"));
        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public void 退回节点_优先取上一历史节点()
        => Assert.Equal("apply", WorkflowPath.ResolveBackNode(Nodes(), Skips(), "audit", "apply")!.NodeCode);

    [Fact]
    public void 退回节点_无历史时按跳转线反查()
        => Assert.Equal("audit", WorkflowPath.ResolveBackNode(Nodes(), Skips(), "end", null)!.NodeCode);

    [Fact]
    public void 退回节点_上一节点为网关时应继续追溯()
    {
        var nodes = new List<FlowNode>
        {
            new() { NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人" },
            new() { NodeType = WorkflowNodeType.Serial, NodeCode = "gw", NodeName = "网关" },
            new() { NodeType = WorkflowNodeType.Between, NodeCode = "audit", NodeName = "经理" }
        };
        var skips = new List<FlowSkip>
        {
            new() { NowNodeCode = "apply", NextNodeCode = "gw", SkipType = WorkflowSkipType.Pass },
            new() { NowNodeCode = "gw", NextNodeCode = "audit", SkipType = WorkflowSkipType.Pass }
        };

        Assert.Equal("apply", WorkflowPath.ResolveBackNode(nodes, skips, "audit", null)!.NodeCode);
    }
}

/// <summary>流程变量合并（对应源 mergeVariable：旧值保留、新值覆盖）</summary>
public class WorkflowVariablesTests
{
    [Fact]
    public void 合并_应保留旧键并覆盖同名键()
    {
        var merged = WorkflowVariables.Merge("{\"amount\":100,\"days\":2}",
            new Dictionary<string, object?> { ["amount"] = 300, ["reason"] = "事假" });

        Assert.Equal(300, WorkflowVariables.ReadLong(merged, "amount"));
        Assert.Equal(2, WorkflowVariables.ReadLong(merged, "days"));
        Assert.Equal("事假", WorkflowVariables.ReadString(merged, "reason"));
    }

    [Fact]
    public void 非法json应按空对象处理()
    {
        var merged = WorkflowVariables.Merge("not-json", new Dictionary<string, object?> { ["a"] = 1 });

        Assert.Equal(1, WorkflowVariables.ReadLong(merged, "a"));
    }

    [Fact]
    public void 缺失键应返回空()
    {
        Assert.Null(WorkflowVariables.ReadString("{}", "missing"));
        Assert.Null(WorkflowVariables.ReadLong("{}", "missing"));
    }
}

/// <summary>节点办理人解析（对应源 convertPermissions：用户/角色/部门/岗位/表达式）</summary>
public class WorkflowAssigneeServiceTests
{
    private static WorkflowAssigneeService CreateService(out ISystemDirectory directory)
    {
        directory = Substitute.For<ISystemDirectory>();
        directory.GetUserIdsByRoleIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([11L, 12L]);
        directory.GetUserIdsByDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns([21L]);
        directory.GetUserIdsByPostIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([31L]);
        return new WorkflowAssigneeService(directory);
    }

    [Fact]
    public async Task 纯用户id_应直接返回()
    {
        var service = CreateService(out _);

        var users = await service.ResolveAsync("1,2", 99);

        Assert.Equal([1L, 2L], users);
    }

    [Fact]
    public async Task 角色部门岗位_应经目录解析()
    {
        var service = CreateService(out _);

        Assert.Equal([11L, 12L], await service.ResolveAsync("role:5", 99));
        Assert.Equal([21L], await service.ResolveAsync("dept:6", 99));
        Assert.Equal([31L], await service.ResolveAsync("post:7", 99));
    }

    [Fact]
    public async Task 发起人表达式_应解析为发起人()
    {
        var service = CreateService(out _);

        Assert.Equal([99L], await service.ResolveAsync("${initiator}", 99));
    }

    [Fact]
    public async Task 表达式未注册Bean时应明确拒绝()
    {
        var service = CreateService(out _);

        var ex = await Assert.ThrowsAsync<DomainException>(() => service.ResolveAsync("#{@user.evalVar(#handler)}", 99));
        Assert.Contains("未配置 SpEL Bean 解析器", ex.Message);
    }

    [Fact]
    public async Task 变量表达式应按流程变量取值()
    {
        var service = CreateService(out _);

        var users = await service.ResolveAsync("${approver}", 99,
            new Dictionary<string, object?> { ["approver"] = 66L });

        Assert.Equal([66L], users);
    }

    [Fact]
    public async Task 空配置应拒绝()
    {
        var service = CreateService(out _);

        await Assert.ThrowsAsync<DomainException>(() => service.ResolveAsync(" ", 99));
    }
}
