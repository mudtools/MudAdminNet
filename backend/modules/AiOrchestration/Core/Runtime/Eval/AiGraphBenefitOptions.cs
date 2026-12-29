namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 图谱收益评测阈值（<c>Ai:Replay:GraphBenefit</c>）：复用评测链量化图谱抽取的召回收益，
/// 三项同时达标才允许默认推荐开启图谱；未达标保持默认关闭（保留能力、不默认启用）。
/// </summary>
public sealed class AiGraphBenefitOptions
{
    /// <summary>收益评测总闸：关闭时拒绝发起图谱收益评测。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>多跳问题占比下限：多跳样本不足以支撑结论时不推荐。</summary>
    public double MinMultiHopRatio { get; set; } = 0.2;

    /// <summary>答案质量增益下限（图谱策略平均分 − 基线策略平均分）。</summary>
    public double MinAnswerQualityLift { get; set; } = 0.1;

    /// <summary>图谱侧引用准确率下限（关键论断有引用支撑的比例）。</summary>
    public double MinCitationAccuracy { get; set; } = 0.6;

    /// <summary>校验区间（0~1）；返回错误描述或 null。</summary>
    public string? GetValidationError()
    {
        if (MinMultiHopRatio is < 0 or > 1)
        {
            return $"{AiReplayOptions.SectionName}:GraphBenefit:MinMultiHopRatio 必须在 0~1 之间";
        }

        if (MinCitationAccuracy is < 0 or > 1)
        {
            return $"{AiReplayOptions.SectionName}:GraphBenefit:MinCitationAccuracy 必须在 0~1 之间";
        }

        return null;
    }
}
