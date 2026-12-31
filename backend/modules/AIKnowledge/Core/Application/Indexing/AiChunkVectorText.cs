using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

/// <summary>
/// 分块向量化文本的唯一裁决点（docs/需求说明-06-AI知识库.md）。
/// 正文非空且带摘要时按「摘要 + 换行 + 正文」送排，让向量同时编码概述与细节，长文档召回更稳。
/// 占位块只允许用「摘要 + 换行 + 关键词」，绝不把前缀或描述当成可引用正文送入 embedding；
/// 其余块正文为空时同样回退到关键词通道，绝不把空串喂给 embedding——内置向量库会静默跳过该行，
/// 外部提供程序则可能直接报错，两种表现都会让“索引成功”变成假象。
/// </summary>
internal static class AiChunkVectorText
{
    /// <summary>取该块实际应送入 embedding 的文本；为空表示这块没有任何可索引语义。</summary>
    public static string Resolve(string content, string? keywords, string? summary = null,
        string contentKind = ChunkContentKind.Text)
    {
        var hasBody = contentKind != ChunkContentKind.Placeholder && !string.IsNullOrWhiteSpace(content);
        if (hasBody)
        {
            return string.IsNullOrWhiteSpace(summary) ? content : summary + "\n" + content;
        }

        var parts = new[] { summary, keywords }.Where(part => !string.IsNullOrWhiteSpace(part));
        return string.Join("\n", parts);
    }
}
