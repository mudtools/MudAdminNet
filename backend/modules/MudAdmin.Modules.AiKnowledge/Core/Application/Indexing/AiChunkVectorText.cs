namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

/// <summary>
/// 分块向量化文本的唯一裁决点（docs/需求说明-06-AI知识库.md §4.1.3 / §4.2.3）。
/// <para>
/// 正文非空且带摘要时按「摘要 + 换行 + 正文」送排：摘要在前充当语义路标，
/// 让向量同时编码“这块大概讲什么”和“具体说了什么”，长文档召回更稳（评测口径见召回基线）。
/// </para>
/// <para>
/// 正文为空（BUG-01 的纯图形/空表/印章占位块）时回退到「摘要 + 换行 + 关键词」，
/// 绝不把空串喂给 embedding——内置向量库会因空向量静默跳过该行，
/// 外部提供程序则可能直接报错，两种表现都让“索引成功”变成假象。
/// </para>
/// </summary>
internal static class AiChunkVectorText
{
    /// <summary>取该块实际应送入 embedding 的文本；为空表示这块没有任何可索引语义。</summary>
    public static string Resolve(string content, string? keywords, string? summary = null)
    {
        if (!string.IsNullOrWhiteSpace(content))
        {
            return string.IsNullOrWhiteSpace(summary) ? content : summary + "\n" + content;
        }

        var parts = new[] { summary, keywords }.Where(part => !string.IsNullOrWhiteSpace(part));
        return string.Join("\n", parts);
    }
}
