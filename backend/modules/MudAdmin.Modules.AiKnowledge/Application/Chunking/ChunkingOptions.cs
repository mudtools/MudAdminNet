namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>分块策略调参（字符模式与 token 模式并存，按策略取用）。</summary>
public sealed record ChunkingOptions
{
    /// <summary>字符模式单块目标上限。</summary>
    public int TargetChars { get; init; } = 500;

    /// <summary>字符模式相邻块重叠字符数。</summary>
    public int OverlapChars { get; init; } = 80;

    /// <summary>token 模式单块目标上限。</summary>
    public int TargetTokens { get; init; } = 400;

    /// <summary>token 模式相邻块重叠 token 数。</summary>
    public int OverlapTokens { get; init; } = 60;

    /// <summary>tokenizer 模型名（决定编码表）。</summary>
    public string TokenizerModel { get; init; } = "gpt-4";
}
