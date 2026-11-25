namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 内容敏感词掩码（docs/ai-assistant-remediation-plan.md E-6）：
/// 对话正文（用户输入与助手回复）在进入模型/落库/流式下发前按业务敏感词规则替换为别名。
/// <para>
/// 默认实现为直通（不脱敏）；Web 宿主用业务敏感词规则快照提供真实实现
/// （豁免口径与 SensitiveTermMiddleware 一致：超管/声明角色或权限的豁免用户不脱敏）。
/// SSE 端点被中间件整体放行，因此流式回复必须在客户端内自行掩码。
/// </para>
/// </summary>
public interface IAiContentMasker
{
    /// <summary>一次性掩码（用户输入、非流式回复等完整文本）</summary>
    Task<string> MaskAsync(string content, CancellationToken ct = default);

    /// <summary>开启一个流式掩码会话（滑窗保词边界：跨帧被截断的词不会漏掩码）</summary>
    Task<IAiStreamingMask> StartAsync(CancellationToken ct = default);
}

/// <summary>流式掩码会话：<see cref="Push"/> 返回可安全下发的掩码文本，收尾必须调用 <see cref="Flush"/></summary>
public interface IAiStreamingMask
{
    /// <summary>送入一个增量，返回其中可安全下发的部分（可能为空串：仍在词边界窗口内）</summary>
    string Push(string delta);

    /// <summary>冲刷残余窗口（流结束时调用一次），返回最后一段掩码文本</summary>
    string Flush();
}
