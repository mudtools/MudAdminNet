namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 历史裁剪与主动压缩策略（PRD-23 §3.2，节 <c>Ai:Rag:Compaction</c>）：
/// 由对话链路从 <see cref="MudAdmin.SharedKernel.Options.AiOptions.Rag"/> 取值后传入会话存储，
/// 让「触发判定」与「裁剪执行」在同一个加载周期内完成，避免两次读库与两套口径。
/// </summary>
/// <param name="MinKeptTurns">任何情况下保底的最近轮数；0 表示只保留最新一条（退化为旧行为）。</param>
/// <param name="TriggerRatio">
/// 触发比（0.1–0.95）：未压缩历史估算 token 达到可用预算该比例即触发摘要压缩；
/// &lt;=0 表示关闭主动压缩（只做预算裁剪）。
/// </param>
/// <param name="TargetRatio">压缩后目标水位（0.05–0.9）；仅触发时用于收紧本轮预算。</param>
public sealed record AiCompactionPolicy(int MinKeptTurns, double TriggerRatio, double TargetRatio)
{
    /// <summary>关闭主动压缩、不强制保底轮次（仅按字符预算裁剪，行为与改造前一致）。</summary>
    public static AiCompactionPolicy Disabled { get; } = new(0, 0d, 1d);

    /// <summary>参数钳制：非法比值按部署默认值回落，避免配置抖动直接放大裁剪。</summary>
    public AiCompactionPolicy Normalize() => new(
        Math.Max(0, MinKeptTurns),
        TriggerRatio is > 0 and < 0.1 ? 0.1 : TriggerRatio is > 0.95 ? 0.95 : TriggerRatio,
        Math.Clamp(TargetRatio, 0.05, 0.9));
}
