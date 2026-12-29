using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>流程设计器部署配置。</summary>
public sealed class WorkflowDesignerOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "Workflow:Designer";

    /// <summary>流程图状态颜色，顺序为已办理、待办理、未办理。</summary>
    public string[] ChartStatusColor { get; set; } = [];

    /// <summary>流程图是否显示顶部文字。</summary>
    public bool TopTextShow { get; set; } = true;

    /// <summary>空数组配置回退到领域状态色，避免流程图丢失三态颜色。</summary>
    public IReadOnlyList<string> ResolveChartStatusColor()
        => ChartStatusColor is { Length: > 0 } colors ? colors : WorkflowChartStatus.Colors;
}
