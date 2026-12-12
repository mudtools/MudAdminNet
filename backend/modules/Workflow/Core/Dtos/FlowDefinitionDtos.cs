using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>流程定义视图（对应源 FlowDefinitionVo；分类名称经模块翻译实现回填）</summary>
public class FlowDefinitionVo
{
    /// <summary>流程定义主键</summary>
    public long Id { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>删除标记</summary>
    public string? DelFlag { get; set; }

    /// <summary>流程定义编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程定义名称</summary>
    public string? FlowName { get; set; }

    /// <summary>流程分类id</summary>
    public string? Category { get; set; }

    /// <summary>流程分类名称（翻译回填）</summary>
    [Translation(Domain.WorkflowConstants.CategoryIdToName, Mapper = nameof(Category))]
    public string? CategoryName { get; set; }

    /// <summary>流程版本</summary>
    public string? Version { get; set; }

    /// <summary>是否发布（0未发布 1已发布 9失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>设计修订号；每次成功设计写入递增</summary>
    public long DesignRevision { get; set; }

    /// <summary>精确表单绑定</summary>
    public WorkflowFormBinding FormBinding { get; set; }

    /// <summary>审批表单是否自定义（Y是 N否，仅兼容读视图）</summary>
    public string? FormCustom { get; set; }

    /// <summary>审批表单路径</summary>
    public string? FormPath { get; set; }

    /// <summary>流程激活状态（0挂起 1激活）</summary>
    public int ActivityStatus { get; set; }

    /// <summary>监听器类型</summary>
    public string? ListenerType { get; set; }

    /// <summary>监听器路径</summary>
    public string? ListenerPath { get; set; }

    /// <summary>扩展字段，预留给业务系统使用</summary>
    public string? Ext { get; set; }
}

/// <summary>
/// 流程定义业务对象（对应源 POST/PUT /workflow/definition 绑定的 FlowDefinition 实体字段）。
/// 新增/修改只操作定义主表；节点与跳转由设计器保存（/workflow/designer/**）或导入 JSON 维护。
/// </summary>
public class FlowDefinitionBo
{
    /// <summary>主键（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>流程编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程名称</summary>
    public string? FlowName { get; set; }

    /// <summary>设计器模型（当前仅 MIMIC；经典画布已移除）</summary>
    public string? ModelValue { get; set; }

    /// <summary>流程分类id</summary>
    public string? Category { get; set; }

    /// <summary>定义级结构化表单绑定；缺省表示不修改，NONE 表示显式清除</summary>
    public WorkflowFormBindingDto? FormBinding { get; set; }

    /// <summary>期望设计修订号（全局 JSON 使用字符串；更新写路径必填）</summary>
    public string? ExpectedRevision { get; set; }

    /// <summary>监听器类型</summary>
    public string? ListenerType { get; set; }

    /// <summary>监听器路径</summary>
    public string? ListenerPath { get; set; }

    /// <summary>扩展字段，预留给业务系统使用</summary>
    public string? Ext { get; set; }
}

/// <summary>取消发布请求；期望修订号用于拒绝过期页面操作</summary>
public sealed class UnPublishFlowDefinitionBo
{
    /// <summary>期望设计修订号（字符串）</summary>
    public string? ExpectedRevision { get; set; }
}
