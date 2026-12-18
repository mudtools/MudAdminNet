using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>精确表单绑定：快照优先、结构严格、版本一致，非法配置不得回落旧文本或节点</summary>
public sealed class WorkflowFormBindingTests
{
    private static string Online(long formId, long versionId)
        => WorkflowFormBinding.Online(formId, versionId).ToStorageJson()!;

    private static string Business(string route)
        => WorkflowFormBinding.Business(route).ToStorageJson()!;

    [Fact]
    public void 在线绑定_存储与解析同时保留表单和版本()
    {
        var binding = WorkflowFormBinding.FromStorage(Online(99, 9901));

        Assert.True(binding.IsOnline);
        Assert.Equal(99L, binding.FormId);
        Assert.Equal(9901L, binding.FormVersionId);
        Assert.Null(binding.Route);
        Assert.Equal(Online(99, 9901), binding.ToStorageJson());
    }

    [Fact]
    public void 在线绑定_兼容字符串数字标识但仍要求版本()
    {
        var binding = WorkflowFormBinding.FromStorage(
            """{"kind":"ONLINE","formId":"99","formVersionId":"9901"}""");

        Assert.Equal(WorkflowFormBinding.Online(99, 9901), binding);
    }

    [Theory]
    [InlineData("""{"kind":"ONLINE","formId":99}""")]
    [InlineData("""{"kind":"ONLINE","formVersionId":9901}""")]
    [InlineData("""{"kind":"ONLINE","formId":99,"formVersionId":0}""")]
    [InlineData("""{"kind":"ONLINE","formId":99,"formVersionId":9901,"route":"/legacy"}""")]
    [InlineData("""{"kind":"ONLINE","formId":99,"formVersionId":9901,"route":1}""")]
    [InlineData("""{"kind":"BUSINESS","formId":99,"route":"/legacy"}""")]
    [InlineData("""{"kind":"BUSINESS","formId":null,"route":"/legacy"}""")]
    [InlineData("""{"kind":"BUSINESS","formVersionId":null,"route":"/legacy"}""")]
    [InlineData("not-json")]
    public void 非法或不完整绑定_统一返回未绑定(string json)
    {
        Assert.Equal(WorkflowFormBinding.None, WorkflowFormBinding.FromStorage(json));
    }

    [Fact]
    public void 业务绑定_只能保存路由()
    {
        var binding = WorkflowFormBinding.FromStorage(Business(" /workflow/leave "));

        Assert.True(binding.IsBusiness);
        Assert.Equal("/workflow/leave", binding.Route);
        Assert.Null(binding.FormId);
        Assert.Null(binding.FormVersionId);
        Assert.Equal("""{"kind":"BUSINESS","route":"/workflow/leave"}""", binding.ToStorageJson());
    }

    [Fact]
    public void 解析_快照优先于节点()
    {
        var binding = WorkflowFormBinding.Resolve(Online(99, 9901), Online(8, 8001));

        Assert.Equal(WorkflowFormBinding.Online(99, 9901), binding);
    }

    [Fact]
    public void 解析_快照为空回退节点()
    {
        var binding = WorkflowFormBinding.Resolve("", Online(8, 8001));

        Assert.Equal(WorkflowFormBinding.Online(8, 8001), binding);
    }

    [Fact]
    public void 解析_快照非法时阻断回落节点()
    {
        var binding = WorkflowFormBinding.Resolve("""{"kind":"ONLINE","formId":8}""", Online(8, 8001));

        Assert.Equal(WorkflowFormBindingKind.None, binding.Kind);
    }

    [Fact]
    public void 解析_业务表单快照不回落节点()
    {
        var binding = WorkflowFormBinding.Resolve(Business("/workflow/leave"), Online(8, 8001));

        Assert.True(binding.IsBusiness);
        Assert.Equal("/workflow/leave", binding.Route);
    }

    [Fact]
    public void 解析_旧文本表单配置不回落()
    {
        Assert.Equal(WorkflowFormBinding.None, WorkflowFormBinding.Resolve("Y", "/workflow/leave"));
        Assert.Equal(WorkflowFormBinding.None, WorkflowFormBinding.Resolve("/workflow/leave", null));
    }

    [Fact]
    public void 解析_两级都为空返回未绑定()
    {
        Assert.Equal(WorkflowFormBinding.None, WorkflowFormBinding.Resolve(null, null));
    }

    [Fact]
    public void 发起解析_取开始节点绑定()
    {
        var applyNode = new FlowNode { FormBinding = Online(8, 8001) };

        var binding = WorkflowFormBinding.ResolveForStart(applyNode);

        Assert.Equal(WorkflowFormBinding.Online(8, 8001), binding);
    }

    [Fact]
    public void 发起解析_开始节点无绑定时返回未绑定()
    {
        Assert.Equal(WorkflowFormBinding.None, WorkflowFormBinding.ResolveForStart(new FlowNode()));
    }

    [Fact]
    public void 节点解析_未配置时沿用默认绑定()
    {
        var defaultBinding = WorkflowFormBinding.Online(12, 12001);

        var binding = WorkflowFormBinding.ResolveForNode(new FlowNode(), defaultBinding);

        Assert.Equal(defaultBinding, binding);
    }

    [Fact]
    public void 节点解析_节点显式绑定覆盖默认绑定()
    {
        var node = new FlowNode { FormBinding = Business("/workflow/leave") };

        var binding = WorkflowFormBinding.ResolveForNode(node, WorkflowFormBinding.Online(12, 12001));

        Assert.True(binding.IsBusiness);
        Assert.Equal("/workflow/leave", binding.Route);
    }

    [Fact]
    public void 实例一致性_同一在线表单同一版本允许()
    {
        WorkflowFormBinding.Online(1, 1001).EnsureMatchesInstance(WorkflowFormBinding.Online(1, 1001));
    }

    [Fact]
    public void 实例一致性_在线表单版本不一致拒绝()
    {
        var error = Assert.Throws<DomainException>(() =>
            WorkflowFormBinding.Online(1, 1002).EnsureMatchesInstance(WorkflowFormBinding.Online(1, 1001)));

        Assert.Contains("表单版本", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 实例一致性_在线表单标识不一致拒绝()
    {
        Assert.Throws<DomainException>(() =>
            WorkflowFormBinding.Online(2, 1001).EnsureMatchesInstance(WorkflowFormBinding.Online(1, 1001)));
    }

    [Fact]
    public void 实例一致性_业务表单按路由比较()
    {
        WorkflowFormBinding.Business("/workflow/leave").EnsureMatchesInstance(
            WorkflowFormBinding.Business("/workflow/leave"));
        Assert.Throws<DomainException>(() =>
            WorkflowFormBinding.Business("/workflow/overtime").EnsureMatchesInstance(
                WorkflowFormBinding.Business("/workflow/leave")));
    }

    [Fact]
    public void 定义一致性_同一在线表单同一版本允许()
    {
        var (nodes, skips) = FlowSkeleton.Build(1);
        nodes.Single(node => node.NodeCode == FlowSkeleton.ApplyCode).FormBinding = Online(1, 1001);
        nodes.Single(node => node.NodeCode == FlowSkeleton.EndCode).FormBinding = Online(1, 1001);

        WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
    }

    [Fact]
    public void 定义一致性_节点在线表单版本必须与申请节点一致()
    {
        var (nodes, skips) = FlowSkeleton.Build(1);
        var apply = nodes.Single(node => node.NodeCode == FlowSkeleton.ApplyCode);
        apply.FormBinding = Online(1, 1001);
        var approval = nodes.Single(node => node.NodeCode == FlowSkeleton.EndCode);
        approval.FormBinding = Online(1, 1002);

        var error = Assert.Throws<DomainException>(() =>
            WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips));

        Assert.Contains("同一精确表单版本", error.Message, StringComparison.Ordinal);
    }
}
