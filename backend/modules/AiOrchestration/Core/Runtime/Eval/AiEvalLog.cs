using Microsoft.Extensions.Logging;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>评测批跑与图谱收益的结构化日志（LoggerMessage 源生成，保持既有事件文案不变）。</summary>
internal static partial class AiEvalLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "评测批跑收口 CAS 未命中（已被接管或已收口）：runId={RunId}")]
    public static partial void LogEvalCompleteConflict(ILogger logger, long runId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "图谱收益评测完成：runId={RunId}, recommended={Recommended}, "
                  + "multiHopRatio={MultiHopRatio}, answerQualityLift={AnswerQualityLift}")]
    public static partial void LogGraphBenefitEvaluated(ILogger logger, long runId, bool recommended,
        double multiHopRatio, double answerQualityLift);
}
