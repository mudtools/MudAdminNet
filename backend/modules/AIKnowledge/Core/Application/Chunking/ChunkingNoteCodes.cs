namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>切块注记的稳定结构化前缀：文档诊断与测试按前缀识别回落事件，不再各自硬编码文案。</summary>
internal static class ChunkingNoteCodes
{
    /// <summary>问答预设/算子未识别为问答形态，已回落通用分块策略。</summary>
    public const string QaShapeFallback = "qa_shape_fallback:";
}
