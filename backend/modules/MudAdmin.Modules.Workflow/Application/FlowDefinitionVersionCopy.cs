using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 流程定义版本复制（源 copyDef 语义）：生成同编码的下一版本草稿，节点/跳转整体复制；
/// 落库前做结构校验，避免复制出前端打不开的定义。
/// </summary>
internal static class FlowDefinitionVersionCopy
{
    public static async Task<FlowDefinition> CopyAsync(IFlowDefinitionRepository repository, FlowDefinition source,
        CancellationToken cancellationToken)
    {
        var siblings = await repository.GetByFlowCodeAsync(source.FlowCode, cancellationToken);
        var definition = new FlowDefinition
        {
            FlowCode = source.FlowCode,
            FlowName = source.FlowName,
            // 历史数据可能是经典画布：复制出的新版本统一按 MIMIC 落库
            ModelValue = WorkflowConstants.DesignerModelMimic,
            Category = source.Category,
            Version = FlowDefinitionRules.NextVersion(siblings.Select(item => ((string?)item.Version, item.CreateTime))),
            IsPublish = WorkflowPublishStatus.Unpublished,
            FormCustom = source.FormCustom,
            FormPath = source.FormPath,
            ActivityStatus = source.ActivityStatus,
            ListenerType = source.ListenerType,
            ListenerPath = source.ListenerPath,
            Ext = source.Ext,
            DefConfig = source.DefConfig
        };
        var nodes = (await repository.GetNodesAsync(source.Id, cancellationToken)).Select(node => new FlowNode
        {
            NodeType = node.NodeType,
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            PermissionFlag = node.PermissionFlag,
            NodeRatio = node.NodeRatio,
            Coordinate = node.Coordinate,
            AnyNodeSkip = node.AnyNodeSkip,
            ListenerType = node.ListenerType,
            ListenerPath = node.ListenerPath,
            FormCustom = node.FormCustom,
            FormPath = node.FormPath,
            Ext = node.Ext,
            EventType = node.EventType,
            EventName = node.EventName,
            AttachedToNodeCode = node.AttachedToNodeCode,
            Interrupting = node.Interrupting
        }).ToList();

        var skips = (await repository.GetSkipsAsync(source.Id, cancellationToken)).Select(skip => new FlowSkip
        {
            NowNodeCode = skip.NowNodeCode,
            NowNodeType = skip.NowNodeType,
            NextNodeCode = skip.NextNodeCode,
            NextNodeType = skip.NextNodeType,
            SkipName = skip.SkipName,
            SkipType = skip.SkipType,
            SkipCondition = skip.SkipCondition,
            Coordinate = skip.Coordinate
        }).ToList();

        FlowDefinitionRules.Structure(definition, nodes, skips);

        await repository.AddAsync(definition, cancellationToken);

        foreach (var node in nodes)
        {
            node.DefinitionId = definition.Id;
        }
        foreach (var skip in skips)
        {
            skip.DefinitionId = definition.Id;
        }

        await repository.AddNodesAsync(nodes, cancellationToken);
        await repository.AddSkipsAsync(skips, cancellationToken);
        return definition;
    }
}
