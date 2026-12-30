using Microsoft.Extensions.Logging;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>评测回归漂移与自动回归登记的结构化日志（LoggerMessage 源生成）。</summary>
internal static partial class AiEvalRegressionLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "评测回归漂移告警：runId={RunId}, regressions={Count}, driftThreshold={DriftThreshold}")]
    public static partial void LogEvalRegressions(ILogger logger, long runId, int count, double driftThreshold);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "自动回归登记失败（不影响生产运行收口）：runId={RunId}")]
    public static partial void LogAutoRegressionFailed(ILogger logger, Exception exception, long runId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "自动回归默认评测集已创建：setId={SetId}, agentVersionId={AgentVersionId}")]
    public static partial void LogAutoRegressionSetCreated(ILogger logger, long setId, long agentVersionId);
}
