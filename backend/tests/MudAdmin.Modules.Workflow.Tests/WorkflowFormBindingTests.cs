using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>绑定解析唯一入口：任务快照 → 节点 → 定义级，显式设置即阻断回落</summary>
public sealed class WorkflowFormBindingTests
{
    [Theory]
    // 仅定义级
    [InlineData(null, null, null, null, "Y", "12", WorkflowFormBindingKind.Online, 12L, null)]
    // 节点为空串则回退定义级
    [InlineData(null, null, "", null, "Y", "12", WorkflowFormBindingKind.Online, 12L, null)]
    // 节点显式覆盖定义级
    [InlineData(null, null, "Y", "8", "Y", "12", WorkflowFormBindingKind.Online, 8L, null)]
    // 节点显式 N 阻断定义级，返回业务表单路由
    [InlineData(null, null, "N", "/workflow/leave", "Y", "12", WorkflowFormBindingKind.Business, null, "/workflow/leave")]
    // 定义级业务表单
    [InlineData(null, null, null, null, "N", "/workflow/leave", WorkflowFormBindingKind.Business, null, "/workflow/leave")]
    // 任务快照优先于节点与定义
    [InlineData("Y", "99", "Y", "8", "Y", "12", WorkflowFormBindingKind.Online, 99L, null)]
    // 任务快照为业务表单时不再看节点
    [InlineData("N", "/workflow/leave", "Y", "8", "Y", "12", WorkflowFormBindingKind.Business, null, "/workflow/leave")]
    // 已建任务快照为空（历史数据）才回落到节点
    [InlineData("", null, "Y", "8", "Y", "12", WorkflowFormBindingKind.Online, 8L, null)]
    // 显式 Y 但路径非法：阻断回退，避免串到定义级另一张表单
    [InlineData(null, null, "Y", "abc", "Y", "12", WorkflowFormBindingKind.None, null, null)]
    // 全都未设置
    [InlineData(null, null, null, null, null, null, WorkflowFormBindingKind.None, null, null)]
    public void 解析_快照节点定义三级且显式设置阻断回落(
        string? snapshotCustom, string? snapshotPath,
        string? nodeCustom, string? nodePath,
        string? definitionCustom, string? definitionPath,
        WorkflowFormBindingKind kind, long? formId, string? route)
    {
        var binding = WorkflowFormBinding.Resolve(snapshotCustom, snapshotPath,
            nodeCustom, nodePath, definitionCustom, definitionPath);

        Assert.Equal(kind, binding.Kind);
        Assert.Equal(formId, binding.FormId);
        Assert.Equal(route, binding.Route);
    }

    [Fact]
    public void 发起解析_申请节点优先于定义级()
    {
        var definition = new FlowDefinition { FormCustom = "Y", FormPath = "12" };
        var applyNode = new FlowNode { FormCustom = "Y", FormPath = "8" };

        var binding = WorkflowFormBinding.ResolveForStart(applyNode, definition);

        Assert.True(binding.IsOnline);
        Assert.Equal(8L, binding.FormId);
    }
}
