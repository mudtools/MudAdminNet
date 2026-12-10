namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// token 计数端口（PRD-23 §3.2 V4）：让「触发判定」与「裁剪执行」使用同一套 token 口径。
/// 实现位于 <c>MudAdmin.Ai</c>（复用 <c>AiTokenEstimator</c>，tokenizer 不可用时退化启发式）；
/// 会话存储只依赖本端口，不感知 tokenizer 实现。
/// </summary>
public interface IAiTokenCounter
{
    /// <summary>统计文本 token 数（空文本返回 0）。</summary>
    int Count(string text);

    /// <summary>
    /// 把字符预算换算为 token 预算：按 tokenizer 实测的「全角字符密度」线性放大并向上取整。
    /// <para>
    /// 全角字符是中文上下文里最贵的字符形态（约 1 token/字），因此该换算是<b>保守上界</b>：
    /// 只要保留区 token 数不超过它，就一定不会超过字符预算，避免两套口径在阈值附近抖动。
    /// </para>
    /// </summary>
    int CharsToTokens(int charCount);
}
