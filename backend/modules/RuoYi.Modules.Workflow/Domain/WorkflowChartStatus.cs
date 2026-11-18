namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程图节点状态（对应源 warm-flow <c>ChartStatus</c>）：
/// 0 未办理（灰）1 待办理（橙）2 已办理（绿）。颜色由 <see cref="Colors"/> 按序下发（已办理/待办理/未办理）。
/// </summary>
public static class WorkflowChartStatus
{
    /// <summary>未办理</summary>
    public const int NOT_DONE = 0;

    /// <summary>待办理</summary>
    public const int TO_DO = 1;

    /// <summary>已办理</summary>
    public const int DONE = 2;

    /// <summary>
    /// 三原色（RGB 字符串，顺序与源端 ChartService.getChartRgb 一致：已办理 / 待办理 / 未办理）
    /// </summary>
    public static readonly string[] Colors = ["56,161,105", "245,158,11", "107,114,128"];

    /// <summary>状态名称</summary>
    public static string NameOf(int status) => status switch
    {
        DONE => "已办理",
        TO_DO => "待办理",
        _ => "未办理"
    };
}
