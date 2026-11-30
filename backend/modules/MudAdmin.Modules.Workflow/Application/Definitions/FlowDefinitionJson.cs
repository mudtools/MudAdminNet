using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 流程定义 JSON 编解码（对应源 warm-flow <c>DefJson.copyDef</c> 双向转换 + JsonConvert）：
/// 导出时节点按 flow_node 记录原样输出并挂载其 skipList；导入时拍平为节点/跳转两张表。
/// 序列化契约：camelCase、不做 long→string（保持设计器可读的数字 id）、null 字段保留（对齐 Jackson 默认）。
/// </summary>
public static class FlowDefinitionJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    /// <summary>定义 + 节点 + 跳转 → DefJson（跳转按 NowNodeCode 挂到对应节点）</summary>
    public static DefJson FromEntities(FlowDefinition definition, IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var skipByNow = skips.GroupBy(skip => skip.NowNodeCode)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var nodeList = new List<NodeJson>(nodes.Count);

        // 后端雪花 id 超出 JS 安全整数范围，导出不携带（源 DefJson 也不输出节点/跳转主键）
        foreach (var node in nodes)
        {
            var nodeJson = new NodeJson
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
                FormBinding = WorkflowFormBindingMapper.ToDto(WorkflowFormBinding.FromStorage(node.FormBinding)),
                Ext = node.Ext,
                EventType = node.EventType,
                EventName = node.EventName,
                AttachedToNodeCode = node.AttachedToNodeCode,
                Interrupting = node.Interrupting,
                CreateBy = node.CreateBy?.ToString(CultureInfo.CurrentCulture),
                UpdateBy = node.UpdateBy?.ToString(CultureInfo.CurrentCulture)
            };

            if (skipByNow.TryGetValue(node.NodeCode, out var nodeSkips))
            {
                foreach (var skip in nodeSkips)
                {
                    nodeJson.SkipList.Add(new SkipJson
                    {
                        NowNodeCode = skip.NowNodeCode,
                        NextNodeCode = skip.NextNodeCode,
                        SkipName = skip.SkipName,
                        SkipType = skip.SkipType,
                        SkipCondition = skip.SkipCondition,
                        Coordinate = skip.Coordinate,
                        CreateBy = skip.CreateBy?.ToString(CultureInfo.CurrentCulture),
                        UpdateBy = skip.UpdateBy?.ToString(CultureInfo.CurrentCulture)
                    });
                }
            }

            nodeList.Add(nodeJson);
        }

        // 定义级绑定只是开始节点绑定的视图投影（一表一义：绑定只存节点/任务快照）
        var defaultBinding = ResolveDefaultBinding(nodes, skips);

        return new DefJson
        {
            Id = definition.Id == 0 ? null : definition.Id,
            FlowCode = definition.FlowCode,
            FlowName = definition.FlowName,
            ModelValue = definition.ModelValue,
            Category = definition.Category,
            Icon = definition.Icon,
            Color = definition.Color,
            Description = definition.Description,
            Version = definition.Version,
            IsPublish = definition.IsPublish,
            FormBinding = WorkflowFormBindingMapper.ToDto(defaultBinding),
            DesignRevision = definition.DesignRevision.ToString(CultureInfo.InvariantCulture),
            DefinitionStatus = definition.IsPublish,
            CanEdit = definition.IsPublish == WorkflowPublishStatus.Unpublished,
            ListenerType = definition.ListenerType,
            ListenerPath = definition.ListenerPath,
            Ext = definition.Ext,
            CreateBy = definition.CreateBy?.ToString(CultureInfo.CurrentCulture),
            UpdateBy = definition.UpdateBy?.ToString(CultureInfo.CurrentCulture),
            NodeList = nodeList
        };
    }

    /// <summary>DefJson → 定义 + 节点 + 跳转（id/版本/归属由调用方补齐）</summary>
    public static (FlowDefinition Definition, List<FlowNode> Nodes, List<FlowSkip> Skips) ToEntities(DefJson defJson)
    {
        var definition = new FlowDefinition
        {
            Id = defJson.Id ?? 0,
            FlowCode = defJson.FlowCode ?? string.Empty,
            FlowName = defJson.FlowName ?? string.Empty,
            // 经典画布已移除：缺省归一为 MIMIC；显式传入其它值由 FlowDefinitionRules.Structure 拒绝
            ModelValue = string.IsNullOrWhiteSpace(defJson.ModelValue)
                ? WorkflowConstants.DesignerModelMimic
                : defJson.ModelValue!,
            Category = defJson.Category,
            Icon = defJson.Icon,
            Color = defJson.Color,
            Description = defJson.Description,
            Version = defJson.Version ?? WorkflowConstants.InitialVersion,
            ListenerType = defJson.ListenerType,
            ListenerPath = defJson.ListenerPath,
            Ext = defJson.Ext
        };

        var nodes = new List<FlowNode>(defJson.NodeList.Count);
        var skips = new List<FlowSkip>();
        foreach (var nodeJson in defJson.NodeList)
        {
            nodes.Add(new FlowNode
            {
                NodeType = nodeJson.NodeType ?? WorkflowNodeType.Between,
                NodeCode = nodeJson.NodeCode ?? string.Empty,
                NodeName = nodeJson.NodeName,
                PermissionFlag = nodeJson.PermissionFlag,
                NodeRatio = string.IsNullOrWhiteSpace(nodeJson.NodeRatio) ? "0" : nodeJson.NodeRatio,
                Coordinate = nodeJson.Coordinate,
                AnyNodeSkip = nodeJson.AnyNodeSkip,
                ListenerType = nodeJson.ListenerType,
                ListenerPath = nodeJson.ListenerPath,
                FormBinding = WorkflowFormBindingMapper.Parse(nodeJson.FormBinding).ToStorageJson(),
                Ext = nodeJson.Ext,
                EventType = nodeJson.EventType,
                EventName = nodeJson.EventName,
                AttachedToNodeCode = nodeJson.AttachedToNodeCode,
                Interrupting = nodeJson.Interrupting
            });

            foreach (var skipJson in nodeJson.SkipList)
            {
                skips.Add(new FlowSkip
                {
                    NowNodeCode = string.IsNullOrWhiteSpace(skipJson.NowNodeCode)
                        ? nodeJson.NodeCode ?? string.Empty
                        : skipJson.NowNodeCode!,
                    NextNodeCode = skipJson.NextNodeCode ?? string.Empty,
                    SkipName = skipJson.SkipName,
                    SkipType = skipJson.SkipType,
                    SkipCondition = skipJson.SkipCondition,
                    Coordinate = skipJson.Coordinate
                });
            }
        }

        // 定义级绑定只作为申请节点空绑定时的默认值，节点显式绑定优先。
        var defaultBinding = WorkflowFormBindingMapper.Parse(defJson.FormBinding);
        if (defaultBinding.Kind != WorkflowFormBindingKind.None)
        {
            var applyNode = TryResolveApplyNode(nodes, skips);
            if (applyNode is not null && string.IsNullOrWhiteSpace(applyNode.FormBinding))
            {
                applyNode.FormBinding = defaultBinding.ToStorageJson();
            }
        }

        return (definition, nodes, skips);
    }

    /// <summary>导出视图：开始节点绑定作为定义级默认绑定</summary>
    private static WorkflowFormBinding ResolveDefaultBinding(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
        => WorkflowFormBinding.ResolveForStart(TryResolveApplyNode(nodes, skips));

    private static FlowNode? TryResolveApplyNode(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        if (nodes.Count == 0)
        {
            return null;
        }
        try
        {
            return WorkflowPath.ResolveApplyNode(nodes, skips);
        }
        catch (DomainException)
        {
            return null;
        }
    }

    /// <summary>序列化为设计器/导入文件格式（源 exportJson）</summary>
    public static string Serialize(DefJson defJson) => JsonSerializer.Serialize(defJson, Options);

    /// <summary>解析导入文件（源 importJson）</summary>
    public static DefJson Deserialize(string json)
        => JsonSerializer.Deserialize<DefJson>(json, Options)
           ?? throw new ServiceException("流程定义文件内容为空");
}
