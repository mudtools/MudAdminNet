using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>绑定解析唯一入口：任务快照 → 节点 → 空；某一级显式设置即阻断回落</summary>
public sealed class WorkflowFormBindingTests
{
    private static string Online(long id)
        => new WorkflowFormBinding(WorkflowFormBindingKind.Online, id, null).ToStorageJson()!;

    private static string Business(string route)
        => new WorkflowFormBinding(WorkflowFormBindingKind.Business, null, route).ToStorageJson()!;

    [Fact]
    public void 解析_快照优先于节点()
    {
        var binding = WorkflowFormBinding.Resolve(Online(99), Online(8));

        Assert.Equal(WorkflowFormBindingKind.Online, binding.Kind);
        Assert.Equal(99L, binding.FormId);
    }

    [Fact]
    public void 解析_快照为空回退节点()
    {
        var binding = WorkflowFormBinding.Resolve("", Online(8));

        Assert.Equal(WorkflowFormBindingKind.Online, binding.Kind);
        Assert.Equal(8L, binding.FormId);
    }

    [Fact]
    public void 解析_快照非法时阻断回落节点()
    {
        var binding = WorkflowFormBinding.Resolve("{\"kind\":\"ONLINE\"}", Online(8));

        Assert.Equal(WorkflowFormBindingKind.None, binding.Kind);
    }

    [Fact]
    public void 解析_业务表单快照不回落节点()
    {
        var binding = WorkflowFormBinding.Resolve(Business("/workflow/leave"), Online(8));

        Assert.Equal(WorkflowFormBindingKind.Business, binding.Kind);
        Assert.Equal("/workflow/leave", binding.Route);
    }

    [Fact]
    public void 解析_两级都为空返回未绑定()
    {
        var binding = WorkflowFormBinding.Resolve(null, null);

        Assert.Equal(WorkflowFormBindingKind.None, binding.Kind);
    }

    [Fact]
    public void 发起解析_取开始节点绑定()
    {
        var applyNode = new FlowNode { FormBinding = Online(8) };

        var binding = WorkflowFormBinding.ResolveForStart(applyNode);

        Assert.True(binding.IsOnline);
        Assert.Equal(8L, binding.FormId);
    }

    [Fact]
    public void 发起解析_开始节点无绑定时返回未绑定()
    {
        var binding = WorkflowFormBinding.ResolveForStart(new FlowNode());

        Assert.Equal(WorkflowFormBindingKind.None, binding.Kind);
    }

    [Fact]
    public void 节点解析_未配置时沿用默认绑定()
    {
        var defaultBinding = new WorkflowFormBinding(WorkflowFormBindingKind.Online, 12, null);

        var binding = WorkflowFormBinding.ResolveForNode(new FlowNode(), defaultBinding);

        Assert.Equal(12L, binding.FormId);
    }

    [Fact]
    public void 节点解析_节点显式绑定覆盖默认绑定()
    {
        var defaultBinding = new WorkflowFormBinding(WorkflowFormBindingKind.Online, 12, null);
        var node = new FlowNode { FormBinding = Business("/workflow/leave") };

        var binding = WorkflowFormBinding.ResolveForNode(node, defaultBinding);

        Assert.Equal(WorkflowFormBindingKind.Business, binding.Kind);
        Assert.Equal("/workflow/leave", binding.Route);
    }
}
