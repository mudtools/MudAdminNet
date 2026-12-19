namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>库级分块预设名称（组合策略 + 参数模板，不新增策略类）。</summary>
public static class AiKnowledgeChunkingPresets
{
    public const string Paper = "paper";
    public const string Laws = "laws";
    public const string Table = "table";
    public const string Presentation = "presentation";
    public const string One = "one";
    public const string Qa = "qa";

    public static bool IsKnown(string? name)
        => name is Paper or Laws or Table or Presentation or One or Qa;
}
