namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程定义（flow_definition，warm-flow 12 表模型之一）。
/// 本切片只落地实体与映射：为"分类是否被流程定义占用"提供查询基础，
/// 定义的新增/发布/复制/导入导出与节点跳转解析在后续切片（docs/dotnet10-migration-plan.md §5.6 P5）。
/// 注意：源表无 create_dept 列，故不继承 AuditableEntity，审计列在此显式声明。
/// </summary>
public class FlowDefinition : EntityBase, IAggregateRoot
{
    /// <summary>发布状态：未发布</summary>
    public const int PUBLISH_UNPUBLISHED = 0;

    /// <summary>发布状态：已发布</summary>
    public const int PUBLISH_PUBLISHED = 1;

    /// <summary>发布状态：已失效</summary>
    public const int PUBLISH_EXPIRED = 9;

    /// <summary>激活状态：挂起</summary>
    public const int ACTIVITY_SUSPENDED = 0;

    /// <summary>激活状态：激活</summary>
    public const int ACTIVITY_ACTIVE = 1;

    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程编码</summary>
    public string FlowCode { get; set; } = string.Empty;

    /// <summary>流程名称</summary>
    public string FlowName { get; set; } = string.Empty;

    /// <summary>设计器模型（CLASSICS经典模型 MIMIC仿钉钉模型）</summary>
    public string ModelValue { get; set; } = "CLASSICS";

    /// <summary>流程类别（存流程分类 id 字符串）</summary>
    public string? Category { get; set; }

    /// <summary>流程版本</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>是否发布（0未发布 1已发布 9失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>审批表单是否自定义（Y是 N否）</summary>
    public string? FormCustom { get; set; }

    /// <summary>审批表单路径</summary>
    public string? FormPath { get; set; }

    /// <summary>流程激活状态（0挂起 1激活）</summary>
    public int ActivityStatus { get; set; } = ACTIVITY_ACTIVE;

    /// <summary>监听器类型</summary>
    public string? ListenerType { get; set; }

    /// <summary>监听器路径</summary>
    public string? ListenerPath { get; set; }

    /// <summary>业务详情（业务表对象 json 字符串）</summary>
    public string? Ext { get; set; }

    /// <summary>流程定义配置（自动审批等引擎配置与自定义扩展属性 json）</summary>
    public string? DefConfig { get; set; }

    /// <summary>创建者</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新者</summary>
    public long? UpdateBy { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>删除标志（0代表存在 1代表删除）</summary>
    public string? DelFlag { get; set; } = "0";
}
