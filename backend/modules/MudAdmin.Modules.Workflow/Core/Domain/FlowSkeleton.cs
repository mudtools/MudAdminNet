namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 新建流程定义的最小骨架（开始 → 发起人 → 结束）。
/// 编码与设计器 <c>serializeDocument</c> 的默认值保持一致（start / apply / end），
/// 保证「新增定义 → 打开设计器 → 首次保存」的往返编码不变。
/// 设计器与预览都以节点数据为入口（nodeList 为空无法还原画布），只落定义主表会让新定义
/// 处于「打不开」状态，因此新增定义时一并写入骨架节点与两条审批通过跳转。
/// </summary>
public static class FlowSkeleton
{
    /// <summary>开始节点编码</summary>
    public const string StartCode = "start";

    /// <summary>发起人（申请人）节点编码</summary>
    public const string ApplyCode = "apply";

    /// <summary>结束节点编码</summary>
    public const string EndCode = "end";

    /// <summary>构造骨架节点与跳转（类型回填由 <see cref="FlowDefinitionRules.Structure"/> 完成）</summary>
    public static (List<FlowNode> Nodes, List<FlowSkip> Skips) Build(long definitionId)
    {
        var nodes = new List<FlowNode>
        {
            new()
            {
                DefinitionId = definitionId,
                NodeType = WorkflowNodeType.Start,
                NodeCode = StartCode,
                NodeName = "开始",
                NodeRatio = "0"
            },
            new()
            {
                DefinitionId = definitionId,
                NodeType = WorkflowNodeType.Between,
                NodeCode = ApplyCode,
                NodeName = "发起人",
                PermissionFlag = "${initiator}",
                NodeRatio = "0",
                Ext = "[]"
            },
            new()
            {
                DefinitionId = definitionId,
                NodeType = WorkflowNodeType.End,
                NodeCode = EndCode,
                NodeName = "结束",
                NodeRatio = "0"
            }
        };

        var skips = new List<FlowSkip>
        {
            new()
            {
                DefinitionId = definitionId,
                NowNodeCode = StartCode,
                NextNodeCode = ApplyCode,
                SkipType = WorkflowSkipType.Pass
            },
            new()
            {
                DefinitionId = definitionId,
                NowNodeCode = ApplyCode,
                NextNodeCode = EndCode,
                SkipType = WorkflowSkipType.Pass
            }
        };

        return (nodes, skips);
    }
}
