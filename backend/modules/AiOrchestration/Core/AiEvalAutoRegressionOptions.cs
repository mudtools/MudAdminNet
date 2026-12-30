namespace MudAdmin.Modules.AiOrchestration;

/// <summary>
/// 评测自动回归部署级配置（<c>Ai:Eval:AutoRegression</c>）：登记于 <c>backend/config.manifest.json</c>。
/// 关闭时只保留手工一键生成；开启后对 <c>Source=automation</c> 的运行在收口时自动生成用例并入默认回归集。
/// </summary>
public sealed class AiEvalAutoRegressionOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "Ai:Eval:AutoRegression";

    /// <summary>自动回归总闸：默认关闭，开启后定时/触发运行结束后自动生成用例。</summary>
    public bool Enabled { get; set; }

    /// <summary>漂移告警阈值（0~1）：本次得分较基线跌破达到该值即进入 <c>regressions</c> 并告警。</summary>
    public double DriftThreshold { get; set; } = 0.1;

    /// <summary>校验阈值区间；启动期 ValidateOnStart 调用。</summary>
    public string? GetValidationError()
    {
        if (double.IsNaN(DriftThreshold) || DriftThreshold is < 0 or > 1)
        {
            return $"{SectionName}:DriftThreshold 必须在 0~1 之间";
        }

        return null;
    }
}
