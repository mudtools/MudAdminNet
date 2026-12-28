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

    /// <summary>大纲分块预设：按标题层级组织分段。</summary>
    public const string Outline = "outline";

    /// <summary>摘要分块预设：语义断点切分并附摘要。</summary>
    public const string Summary = "summary";

    /// <summary>增强分块预设：语义断点切分并全量增强关键词/问题/摘要。</summary>
    public const string Enriched = "enriched";

    /// <summary>图片分块预设：以页/图为主的版面整页成块并携带相邻上下文。</summary>
    public const string Picture = "picture";

    /// <summary>邮件分块预设：按会话串成块。</summary>
    public const string Email = "email";

    /// <summary>人工切块预设：按文档提交的人工边界物化，未提交边界时显式报错。</summary>
    public const string Manual = "manual";

    /// <summary>DSL 流水线切块预设占位：需绑定切块管线后启用。</summary>
    public const string Dsl = "dsl";

    /// <summary>判断是否为已知预设名称（调用方应先规范化为小写）。</summary>
    public static bool IsKnown(string? name)
        => name is Paper or Laws or Table or Presentation or One or Qa or Outline or Summary or Enriched
            or Picture or Email or Manual or Dsl;

    /// <summary>
    /// 库详情展示用「切块策略实际生效来源」：库级预设优先，未设置时回落全局策略；
    /// 语义类预设显式标注句向量依赖与降级路径，避免用户把递归块误认为语义块。
    /// </summary>
    public static string DescribeEffectiveSource(string? preset, string globalStrategy)
    {
        var effective = string.IsNullOrWhiteSpace(preset) ? globalStrategy : preset;
        return effective.ToLowerInvariant() switch
        {
            Summary or Enriched => $"{effective}（语义分块：需句向量，缺失时降级为递归字符分块）",
            Qa => $"{effective}（问答对成块：按内容形态判定，docx/pdf 等抽取文本同样生效；无问答结构时回落通用策略）",
            Manual => $"{effective}（人工边界切块：需在文档上提交人工边界，未覆盖区间由自动策略补齐）",
            Dsl => $"{effective}（DSL 流水线切块：需绑定切块管线后生效）",
            _ => effective
        };
    }
}
