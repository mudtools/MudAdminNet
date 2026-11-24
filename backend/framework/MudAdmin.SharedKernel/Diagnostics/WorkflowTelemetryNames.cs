namespace MudAdmin.SharedKernel.Diagnostics;

/// <summary>
/// 工作流引擎可观测名称（ActivitySource / Meter）：
/// 模块侧埋点与宿主侧订阅共用同一常量，避免字符串漂移导致指标静默丢失。
/// </summary>
public static class WorkflowTelemetryNames
{
    /// <summary>工作流 ActivitySource 名</summary>
    public const string ActivitySourceName = "MudAdmin.Workflow";

    /// <summary>工作流 Meter 名</summary>
    public const string MeterName = "MudAdmin.Workflow";
}
