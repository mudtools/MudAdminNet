namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>分块策略调参（字符模式与 token 模式并存，按策略取用）。</summary>
public sealed record ChunkingOptions
{
    /// <summary>字符模式单块目标上限。</summary>
    public int TargetChars { get; init; } = 500;

    /// <summary>字符模式相邻块重叠字符数。</summary>
    public int OverlapChars { get; init; } = 80;

    /// <summary>
    /// 库级重叠百分比（0–50）；非空时优先于 <see cref="OverlapChars"/>，
    /// 生效重叠 = min(目标/2, round(目标 × 百分比 / 100))。
    /// </summary>
    public int? OverlapPercent { get; init; }

    /// <summary>token 模式单块目标上限。</summary>
    public int TargetTokens { get; init; } = 400;

    /// <summary>token 模式相邻块重叠 token 数。</summary>
    public int OverlapTokens { get; init; } = 60;

    /// <summary>tokenizer 模型名（决定编码表）。</summary>
    public string TokenizerModel { get; init; } = "gpt-4";

    /// <summary>语义分块断点分位（0~1）：相邻句相似度低于该分位处切块；越小块越大。</summary>
    public double BreakpointPercentile { get; init; } = 0.25;

    /// <summary>语义分块是否强制在 section 边界断块（避免跨章节合并）。</summary>
    public bool CrossSectionBreak { get; init; } = true;

    /// <summary>
    /// 语义分块所需的预计算句向量（区间为全文坐标）；缺省时语义策略退化为递归分块并记 Warning。
    /// <para>由索引器先算句向量再回传，避免策略内部依赖 embedding 客户端。</para>
    /// </summary>
    public IReadOnlyList<SentenceVector>? SentenceVectors { get; init; }
}
