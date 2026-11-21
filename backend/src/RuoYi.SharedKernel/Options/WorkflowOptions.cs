namespace RuoYi.SharedKernel.Options;

/// <summary>
/// 工作流运行期配置（配置节 <c>Workflow</c>）：与 <see cref="WorkflowCallbackOptions"/>（子节 Callback）互补，
/// 承载模块只读的宿主可见行为开关，避免业务代码裸读配置节。
/// </summary>
public sealed class WorkflowOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Workflow";

    /// <summary>
    /// 流程定时事件扫描开关（缺省开启）：仅用于运维页提示"定时扫描已关闭"，
    /// 实际扫描由 JobWorker 按调度配置执行。
    /// </summary>
    public bool TimerEnabled { get; set; } = true;
}
