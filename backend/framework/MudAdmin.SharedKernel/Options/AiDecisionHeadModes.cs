namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 判定头选路模式（<c>Ai:Rag:Judge:Head:Mode</c>）：本地模型判定 / 远程外置判定 / 关闭。
/// 常量唯一定义在共享层：<c>AiRagJudgeHeadOptions</c> 校验与契约端 <c>IDecisionHead</c> 装配共用，避免两处字面量漂移。
/// </summary>
public static class AiDecisionHeadModes
{
    /// <summary>本地模型判定（复用 DecisionJudge 语义，含 intent/KeepTopN/side/批降级/熔断）</summary>
    public const string Local = "local";

    /// <summary>HTTP 外置判定服务（出站必须经 OutboundPolicyGuard）</summary>
    public const string Remote = "remote";

    /// <summary>关闭判定：全量保留候选、零调用零用量</summary>
    public const string Off = "off";

    /// <summary>把配置值归一化为三种模式之一；未知值按本地处理（启动校验另行拒绝非法值）。</summary>
    public static string NormalizeMode(string? mode)
        => string.Equals(mode, Remote, StringComparison.OrdinalIgnoreCase)
            ? Remote
            : string.Equals(mode, Off, StringComparison.OrdinalIgnoreCase)
                ? Off
                : Local;
}
