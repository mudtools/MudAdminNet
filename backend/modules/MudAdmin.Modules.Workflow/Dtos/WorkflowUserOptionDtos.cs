namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>工作流人员选项（最小投影，不含联系方式、角色、状态等治理字段）。</summary>
public sealed class WorkflowUserOptionVo
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? NickName { get; set; }
    public long? DeptId { get; set; }
}