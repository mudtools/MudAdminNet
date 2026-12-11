namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程定义（flow_definition，warm-flow 核心表）。
/// 语义对齐源 warm-flow <c>DefServiceImpl</c>：版本号按 flowCode 递增、发布时同编码的旧版本按"是否被实例使用"
/// 分别置为已失效(9)/未发布(0)；节点与跳转存放在 flow_node / flow_skip（见 <see cref="FlowNode"/>、<see cref="FlowSkip"/>）。
/// </summary>
public class FlowDefinition : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程编码</summary>
    public string FlowCode { get; set; } = string.Empty;

    /// <summary>流程名称</summary>
    public string FlowName { get; set; } = string.Empty;

    /// <summary>设计器模型（当前仅 MIMIC；经典画布已移除，见 WorkflowConstants.DESIGNER_MODEL_MIMIC）</summary>
    public string ModelValue { get; set; } = WorkflowConstants.DesignerModelMimic;

    /// <summary>流程类别（存流程分类 id 字符串）</summary>
    public string? Category { get; set; }

    /// <summary>流程版本（按 flowCode 递增的整数字符串）</summary>
    public string Version { get; set; } = WorkflowConstants.InitialVersion;

    /// <summary>是否发布（0未发布 1已发布 9已失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>设计修订号；成功更新定义或变更发布状态时递增，用于拒绝过期页面覆盖</summary>
    public long DesignRevision { get; set; }

    /// <summary>流程激活状态（0挂起 1激活）</summary>
    public int ActivityStatus { get; set; } = WorkflowActivityStatus.Active;

    /// <summary>监听器类型</summary>
    public string? ListenerType { get; set; }

    /// <summary>监听器路径</summary>
    public string? ListenerPath { get; set; }

    /// <summary>业务详情（业务表对象 json 字符串）</summary>
    public string? Ext { get; set; }

    /// <summary>发起页图标（Iconify 名称，如 mdi:file-word-outline；为空时前端回退默认图标）</summary>
    public string? Icon { get; set; }

    /// <summary>发起页主题色（#RRGGBB）</summary>
    public string? Color { get; set; }

    /// <summary>发起页说明</summary>
    public string? Description { get; set; }

    /// <summary>已发布或已失效定义禁止原地修改，必须复制为新版本后编辑</summary>
    public void EnsureEditable()
    {
        if (IsPublish != WorkflowPublishStatus.Unpublished)
        {
            throw new DomainException("已发布或已失效的流程定义禁止原地修改，请复制为新版本后编辑");
        }
    }
}
