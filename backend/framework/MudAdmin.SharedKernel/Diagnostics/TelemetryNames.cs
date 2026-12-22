namespace MudAdmin.SharedKernel.Diagnostics;

/// <summary>
/// 平台全部自定义 Meter 与 ActivitySource 名称的唯一注册表，生产埋点与宿主订阅共用。
/// 新增自定义遥测必须在此登记，禁止散落字面量或私有名称常量。
/// </summary>
public static class TelemetryNames
{
    /// <summary>平台业务 Meter（操作日志 / AI 工具 / AI 对话 / 翻译等）</summary>
    public const string PlatformMeter = "MudAdmin";

    /// <summary>平台预留 ActivitySource（当前无生产者，保留挂载点）</summary>
    public const string PlatformActivitySource = "MudAdmin";

    /// <summary>持久化域 Meter（聚合事件 / Outbox）</summary>
    public const string PersistenceMeter = "MudAdmin.Persistence";

    /// <summary>工作流域 Meter</summary>
    public const string WorkflowMeter = "MudAdmin.Workflow";

    /// <summary>工作流域 ActivitySource</summary>
    public const string WorkflowActivitySource = "MudAdmin.Workflow";

    /// <summary>AI 知识库域 Meter（检索/改写 + 索引/向量同步）</summary>
    public const string AiKnowledgeMeter = "MudAdmin.AIKnowledge";

    /// <summary>全量 Meter 名清单，AddMudAdminObservability 按本清单遍历订阅</summary>
    public static IReadOnlyList<string> Meters { get; } =
        [PlatformMeter, PersistenceMeter, WorkflowMeter, AiKnowledgeMeter];

    /// <summary>全量 ActivitySource 名清单，AddMudAdminObservability 按本清单遍历订阅</summary>
    public static IReadOnlyList<string> ActivitySources { get; } =
        [PlatformActivitySource, WorkflowActivitySource];
}
