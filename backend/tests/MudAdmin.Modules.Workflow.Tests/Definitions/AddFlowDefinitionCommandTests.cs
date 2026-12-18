using NSubstitute;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 新增流程定义：除定义主表外必须同时落 MIMIC 骨架节点/跳转。
/// 只有主表时 query-def 返回空 nodeList，设计器无法还原画布，会把定义降级成空白草稿
/// （id/名称/编码/表单绑定全部丢失，再保存还会另建新版本）。
/// </summary>
public class AddFlowDefinitionCommandTests
{
    private const long DefinitionId = 90001L;

    [Fact]
    public async Task 新增定义_同步写入骨架节点与跳转()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        repository.GetByFlowCodeAsync("demo", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowDefinition>>([]));
        FlowDefinition? saved = null;
        repository.When(x => x.AddAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                saved = call.Arg<FlowDefinition>();
                saved.Id = DefinitionId;
            });

        var nodes = new List<FlowNode>();
        var skips = new List<FlowSkip>();
        repository.When(x => x.AddNodesAsync(Arg.Any<IReadOnlyList<FlowNode>>(), Arg.Any<CancellationToken>()))
            .Do(call => nodes.AddRange(call.Arg<IReadOnlyList<FlowNode>>()));
        repository.When(x => x.AddSkipsAsync(Arg.Any<IReadOnlyList<FlowSkip>>(), Arg.Any<CancellationToken>()))
            .Do(call => skips.AddRange(call.Arg<IReadOnlyList<FlowSkip>>()));

        var id = await new AddFlowDefinitionCommandHandler(repository).Handle(
            new AddFlowDefinitionCommand(new FlowDefinitionBo
            {
                FlowCode = "demo",
                FlowName = "演示",
                FormBinding = WorkflowFormBindingMapper.ToDto(WorkflowFormBinding.Business("/workflow/leave"))
            }),
            CancellationToken.None);

        Assert.Equal(DefinitionId, id);
        Assert.NotNull(saved);
        Assert.Equal(0L, saved.DesignRevision);
        Assert.Equal(
            WorkflowFormBinding.Business("/workflow/leave"),
            WorkflowFormBinding.FromStorage(nodes.Single(node => node.NodeCode == FlowSkeleton.ApplyCode).FormBinding));

        Assert.Equal(
            [FlowSkeleton.StartCode, FlowSkeleton.ApplyCode, FlowSkeleton.EndCode],
            nodes.Select(node => node.NodeCode).ToArray());
        Assert.Equal(
            [WorkflowNodeType.Start, WorkflowNodeType.Between, WorkflowNodeType.End],
            nodes.Select(node => node.NodeType).ToArray());
        Assert.All(nodes, node => Assert.Equal(DefinitionId, node.DefinitionId));
        Assert.Equal("${initiator}", nodes[1].PermissionFlag);

        Assert.Equal(2, skips.Count);
        Assert.All(skips, skip => Assert.Equal(DefinitionId, skip.DefinitionId));
        Assert.All(skips, skip => Assert.Equal(WorkflowSkipType.Pass, skip.SkipType));

        var startSkip = skips.Single(skip => skip.NowNodeCode == FlowSkeleton.StartCode);
        Assert.Equal(FlowSkeleton.ApplyCode, startSkip.NextNodeCode);
        Assert.Equal((int?)WorkflowNodeType.Start, startSkip.NowNodeType);
        Assert.Equal((int?)WorkflowNodeType.Between, startSkip.NextNodeType);

        var applySkip = skips.Single(skip => skip.NowNodeCode == FlowSkeleton.ApplyCode);
        Assert.Equal(FlowSkeleton.EndCode, applySkip.NextNodeCode);
        Assert.Equal((int?)WorkflowNodeType.End, applySkip.NextNodeType);
    }

    [Fact]
    public void 骨架_通过结构校验且申请人节点可解析()
    {
        var definition = new FlowDefinition { Id = DefinitionId, FlowCode = "demo", FlowName = "演示" };
        var (nodes, skips) = FlowSkeleton.Build(DefinitionId);

        FlowDefinitionRules.Structure(definition, nodes, skips);

        Assert.Equal(WorkflowConstants.DesignerModelMimic, definition.ModelValue);
        Assert.Equal(FlowSkeleton.ApplyCode, FlowDefinitionRules.ResolveApplyNodeCode(nodes, skips));
        // 发起人节点豁免办理人校验，骨架定义可安全保存并进入设计器
        Assert.Empty(FlowDefinitionRules.FindNodesMissingAssignee(nodes, FlowSkeleton.ApplyCode));
    }

    [Fact]
    public void 骨架_编码与设计器默认编码一致()
    {
        // 前端 serializeDocument 的默认 startCode/applicant.id/endCode 固定为 start/apply/end，
        // 两侧一旦漂移，新定义首次保存会重排节点编码并产生历史实例不兼容。
        Assert.Equal("start", FlowSkeleton.StartCode);
        Assert.Equal("apply", FlowSkeleton.ApplyCode);
        Assert.Equal("end", FlowSkeleton.EndCode);
    }
}
