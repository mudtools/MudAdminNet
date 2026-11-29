using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>结构化流程表单绑定；NONE 在存储层归一为 null。</summary>
public sealed class WorkflowFormBindingDto
{
    public string Kind { get; set; } = "NONE";
    public string? FormId { get; set; }
    public string? FormVersionId { get; set; }
    public string? Route { get; set; }
}

/// <summary>流程工作台组合保存载荷，定义与表单草稿在同一事务提交。</summary>
public sealed class DesignerSaveBo
{
    public string? ExpectedRevision { get; set; }
    public DefJson Definition { get; set; } = new();
    public DesignerSaveFormBo Form { get; set; } = new();
}

/// <summary>组合保存中的表单设计输入。</summary>
public sealed class DesignerSaveFormBo
{
    public string Mode { get; set; } = "none";
    public string? FormId { get; set; }
    public string? FormVersionId { get; set; }
    public string? Schema { get; set; }
    public string? Route { get; set; }
    public JsonElement? Descriptor { get; set; }
    public string? ExpectedFormContentHash { get; set; }
    public string? FormCode { get; set; }
    public string? FormName { get; set; }
    public string? CategoryId { get; set; }
}

/// <summary>组合保存结果，返回下一次编辑所需的并发凭据。</summary>
public sealed class DesignerSaveVo
{
    public string DefinitionId { get; set; } = string.Empty;
    /// <summary>落库后的设计修订号：新增为 0，更新为 expectedRevision + 1</summary>
    public string Revision { get; set; } = "0";
    public WorkflowFormBindingDto? FormBinding { get; set; }
    public string? FormVersionId { get; set; }
    public string? FormContentHash { get; set; }
    public DateTime SavedAt { get; set; }
}

/// <summary>流程发布载荷；在线草稿与定义发布在同一事务完成。</summary>
public sealed class PublishFlowDefinitionBo
{
    public string? ExpectedRevision { get; set; }
    public string? ExpectedFormContentHash { get; set; }
}

/// <summary>设计器只读预检结果。</summary>
public sealed class DesignerValidationVo
{
    public bool Valid { get; set; }
    public List<FlowIssueVo> Issues { get; set; } = [];
}

/// <summary>可按节点、分支与字段定位的设计问题。</summary>
public sealed class FlowIssueVo
{
    public string Level { get; set; } = "error";
    public string Message { get; set; } = string.Empty;
    public string? StepId { get; set; }
    public string? BranchId { get; set; }
    public string? Field { get; set; }
}

/// <summary>精确表单版本及设计元数据。</summary>
public sealed class WorkflowFormDesignVo
{
    public long FormId { get; set; }
    public long FormVersionId { get; set; }
    public int Version { get; set; }
    public int Status { get; set; }
    public string? Schema { get; set; }
    public string? FormContentHash { get; set; }
    public string? FormCode { get; set; }
    public string? FormName { get; set; }
    public string? CategoryId { get; set; }
}
