namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>库级分块预设名称（组合策略 + 参数模板，不新增策略类）。</summary>
public static class AiKnowledgeChunkingPresets
{
    /// <summary>论文分块预设。</summary>
    public const string Paper = "paper";

    /// <summary>法律法规分块预设。</summary>
    public const string Laws = "laws";

    /// <summary>表格分块预设。</summary>
    public const string Table = "table";

    /// <summary>演示文稿分块预设。</summary>
    public const string Presentation = "presentation";

    /// <summary>整篇单块预设。</summary>
    public const string One = "one";

    /// <summary>问答分块预设。</summary>
    public const string Qa = "qa";

    /// <summary>判断是否为已知预设名称（调用方应先规范化为小写）。</summary>
    public static bool IsKnown(string? name)
        => name is Paper or Laws or Table or Presentation or One or Qa;
}
