namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 工作流单据数据（<c>Workflow:FormData</c>）导出护栏。
/// <para>
/// 属内部调优：不落配置文件，默认值即最佳实践；确需放宽时由部署注入
/// <c>Workflow__FormData__ExportMaxRows</c>（键名与本节同构）。
/// </para>
/// </summary>
public sealed class WorkflowFormDataOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Workflow:FormData";

    /// <summary>单次导出最大数据行数：超过直接拒绝，避免把大结果集拉回内存</summary>
    public int ExportMaxRows { get; set; } = 10_000;
}
