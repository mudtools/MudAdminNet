using System.Text.Json;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

/// <summary>
/// 多模态引用绑定：把抽取阶段产出的媒体引用按 UTF-16 区间包含关系挂到可见分块，
/// 序列化为块级 JSON 供召回侧展示与鉴权读取。坐标口径与分段一致（含头不含尾）。
/// </summary>
public static class AiKnowledgeMediaRefBinder
{
    /// <summary>单块最多写入的媒体引用条数（受列宽约束，超出按锚点顺序截断）。</summary>
    internal const int MaxRefsPerChunk = 20;

    public static IReadOnlyList<TextChunk> Apply(IReadOnlyList<DocumentMediaRef>? mediaRefs,
        IReadOnlyList<TextChunk> chunks)
    {
        if (mediaRefs is null || mediaRefs.Count == 0 || chunks.Count == 0)
        {
            return chunks;
        }

        var ordered = mediaRefs.Where(reference => reference.EndPosition > reference.StartPosition)
            .OrderBy(reference => reference.StartPosition)
            .ToArray();
        if (ordered.Length == 0)
        {
            return chunks;
        }

        var result = new TextChunk[chunks.Count];
        var dirty = false;
        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            if (!chunk.IsVisible || chunk.EndPosition <= chunk.StartPosition)
            {
                result[index] = chunk;
                continue;
            }
            List<DocumentMediaRef>? bound = null;
            foreach (var reference in ordered)
            {
                if (reference.StartPosition >= chunk.StartPosition
                    && reference.EndPosition <= chunk.EndPosition)
                {
                    bound ??= [];
                    bound.Add(reference);
                }
            }
            if (bound is null)
            {
                result[index] = chunk;
                continue;
            }
            result[index] = chunk with { MediaRefsJson = Serialize(bound) };
            dirty = true;
        }
        return dirty ? result : chunks;
    }

    /// <summary>列宽受控序列化：超宽时按锚点顺序丢弃尾部引用，至少保留一条。</summary>
    private static string Serialize(List<DocumentMediaRef> bound)
    {
        var refs = bound.Take(MaxRefsPerChunk).ToArray();
        var json = JsonSerializer.Serialize(refs, JsonDefaults.Storage);
        while (json.Length > AiKnowledgeChunk.MaxMediaRefsLength && refs.Length > 1)
        {
            refs = refs[..^1];
            json = JsonSerializer.Serialize(refs, JsonDefaults.Storage);
        }
        return json.Length <= AiKnowledgeChunk.MaxMediaRefsLength
            ? json
            : JsonSerializer.Serialize(refs[..1], JsonDefaults.Storage);
    }
}
