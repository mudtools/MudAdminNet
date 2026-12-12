using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>
/// 流程定义 JSON（对应源 warm-flow <c>DefJson</c>）：设计器保存/导入导出/流程实例快照的统一载体。
/// 字段名与源端 1:1（JSON 序列化为 camelCase），保证设计器与既有导入文件可互通。
/// </summary>
public class DefJson
{
    /// <summary>主键（导入时为 null，由服务端生成）</summary>
    public long? Id { get; set; }

    /// <summary>流程编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程名称</summary>
    public string? FlowName { get; set; }

    /// <summary>
    /// 设计器模型。当前仅 MIMIC（仿钉钉）；经典画布已移除，
    /// 显式传入其它值会在结构校验阶段被拒绝。
    /// </summary>
    public string? ModelValue { get; set; } = "MIMIC";

    /// <summary>流程类别（分类 id 字符串）</summary>
    public string? Category { get; set; }

    /// <summary>发起页图标（Iconify 名称，如 mdi:file-word-outline；为空时前端回退默认图标）</summary>
    public string? Icon { get; set; }

    /// <summary>发起页主题色（#RRGGBB）</summary>
    public string? Color { get; set; }

    /// <summary>发起页说明</summary>
    public string? Description { get; set; }

    /// <summary>流程版本</summary>
    public string? Version { get; set; }

    /// <summary>是否发布（0未发布 1已发布 9已失效；导出时不输出）</summary>
    public int? IsPublish { get; set; }

    /// <summary>定义级结构化表单绑定；存储真源为申请节点绑定</summary>
    public WorkflowFormBindingDto? FormBinding { get; set; }

    /// <summary>设计 revision，使用字符串回传</summary>
    public string? DesignRevision { get; set; }

    /// <summary>定义真实发布状态</summary>
    public int? DefinitionStatus { get; set; }

    /// <summary>当前工作设计是否允许修改</summary>
    public bool? CanEdit { get; set; }

    /// <summary>在线表单精确版本设计载荷</summary>
    public WorkflowFormDesignVo? FormDesign { get; set; }

    /// <summary>监听器类型</summary>
    public string? ListenerType { get; set; }

    /// <summary>监听器路径</summary>
    public string? ListenerPath { get; set; }

    /// <summary>扩展字段，预留给业务系统使用</summary>
    public string? Ext { get; set; }

    /// <summary>创建人</summary>
    public string? CreateBy { get; set; }

    /// <summary>更新人</summary>
    public string? UpdateBy { get; set; }

    /// <summary>全部节点（每个节点自带 skipList）</summary>
    public List<NodeJson> NodeList { get; set; } = [];

    /// <summary>流程实例（仅流程图接口返回）</summary>
    public object? Instance { get; set; }

    /// <summary>流程图三原色（仅流程图接口返回：未办理/待办理/已办理）</summary>
    public List<string>? ChartStatusColor { get; set; }

    /// <summary>流程图是否显示顶部文字（仅流程图接口返回）</summary>
    public bool? TopTextShow { get; set; }

    /// <summary>流程分类树（仅设计器 query-def 返回）</summary>
    public List<TreeVo>? CategoryList { get; set; }

    /// <summary>表单路径树（仅设计器 query-def 返回；来源为表单库已发布在线表单）</summary>
    public List<TreeVo>? FormPathList { get; set; }

    /// <summary>流程图顶部文字（仅流程图接口返回）</summary>
    public string? TopText { get; set; }
}

/// <summary>流程节点 JSON（对应源 warm-flow <c>NodeJson</c>）</summary>
public class NodeJson
{
    /// <summary>节点类型（0开始 1中间 2结束 3互斥网关 4并行网关 5包容网关）</summary>
    public int? NodeType { get; set; }

    /// <summary>节点编码</summary>
    public string? NodeCode { get; set; }

    /// <summary>节点名称</summary>
    public string? NodeName { get; set; }

    /// <summary>权限标识（办理人表达式，多个用 @@ 隔开）</summary>
    public string? PermissionFlag { get; set; }

    /// <summary>流程签署比例值</summary>
    public string? NodeRatio { get; set; }

    /// <summary>坐标</summary>
    public string? Coordinate { get; set; }

    /// <summary>任意结点跳转</summary>
    public string? AnyNodeSkip { get; set; }

    /// <summary>监听器类型</summary>
    public string? ListenerType { get; set; }

    /// <summary>监听器路径</summary>
    public string? ListenerPath { get; set; }

    /// <summary>节点结构化表单绑定；空值表示沿用定义默认绑定</summary>
    public WorkflowFormBindingDto? FormBinding { get; set; }

    /// <summary>节点扩展属性（json）</summary>
    public string? Ext { get; set; }

    /// <summary>事件类型（TIMER_CATCH/MESSAGE_CATCH 等；设计器保存与导入导出必须保留）</summary>
    public string? EventType { get; set; }

    /// <summary>事件名称（消息事件使用）</summary>
    public string? EventName { get; set; }

    /// <summary>边界事件挂载的节点编码</summary>
    public string? AttachedToNodeCode { get; set; }

    /// <summary>是否中断（边界事件）</summary>
    public string? Interrupting { get; set; }

    /// <summary>创建人</summary>
    public string? CreateBy { get; set; }

    /// <summary>更新人</summary>
    public string? UpdateBy { get; set; }

    /// <summary>跳转条件</summary>
    public List<SkipJson> SkipList { get; set; } = [];

    /// <summary>流程图节点状态（0未办理 1待办理 2已办理；仅流程图接口返回）</summary>
    public int? Status { get; set; }

    /// <summary>悬浮提示内容（仅流程图接口返回）</summary>
    public PromptContentVo? PromptContent { get; set; }
}

/// <summary>流程图悬浮提示（对应源 warm-flow PromptContent；只下发文案，样式由前端默认值兜底）</summary>
public class PromptContentVo
{
    /// <summary>提示条目</summary>
    public List<PromptInfoItemVo> Info { get; set; } = [];
}

/// <summary>流程图悬浮提示条目（前缀 + 内容）</summary>
public class PromptInfoItemVo
{
    /// <summary>前缀（如"审批人: "）</summary>
    public string? Prefix { get; set; }

    /// <summary>内容</summary>
    public string? Content { get; set; }
}

/// <summary>节点跳转 JSON（对应源 warm-flow <c>SkipJson</c>）</summary>
public class SkipJson
{
    /// <summary>当前节点编码</summary>
    public string? NowNodeCode { get; set; }

    /// <summary>下一节点编码</summary>
    public string? NextNodeCode { get; set; }

    /// <summary>跳转名称</summary>
    public string? SkipName { get; set; }

    /// <summary>跳转类型（PASS审批通过 REJECT退回）</summary>
    public string? SkipType { get; set; }

    /// <summary>跳转条件</summary>
    public string? SkipCondition { get; set; }

    /// <summary>坐标</summary>
    public string? Coordinate { get; set; }

    /// <summary>创建人</summary>
    public string? CreateBy { get; set; }

    /// <summary>更新人</summary>
    public string? UpdateBy { get; set; }
}
