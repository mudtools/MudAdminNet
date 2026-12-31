namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 分段内容类别的闭合取值。与 <c>SourceKind</c>（auto/manual/dsl，表示"按哪种规则切出来"）正交：
/// 这里描述的是块内容本身是什么，坐标契约、占位治理与容量口径都按它分支。
/// </summary>
public static class ChunkContentKind
{
    /// <summary>普通正文块。</summary>
    public const string Text = "text";

    /// <summary>表格区域切块。</summary>
    public const string Table = "table";

    /// <summary>无语义正文的占位块：纯图形/空表区域锚点或图片页相邻上下文锚点，允许零长区间。</summary>
    public const string Placeholder = "placeholder";

    /// <summary>父子分块的隐藏父行，不参与召回与向量化。</summary>
    public const string HiddenParent = "hidden_parent";

    /// <summary>类别列宽上限；与 <c>ai_knowledge_chunk.content_kind</c> 对齐。</summary>
    public const int MaxLength = 16;

    /// <summary>判断是否为已知内容类别。</summary>
    public static bool IsValid(string? kind)
        => kind is Text or Table or Placeholder or HiddenParent;
}
