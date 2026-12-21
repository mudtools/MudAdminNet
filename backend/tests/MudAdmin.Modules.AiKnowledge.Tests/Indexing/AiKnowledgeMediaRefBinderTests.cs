using System.Text.Json;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing;

/// <summary>
/// 多模态引用绑定：按 UTF-16 区间包含关系挂到可见分块，序列化进块级 JSON。
/// </summary>
public sealed class AiKnowledgeMediaRefBinderTests
{
    private const long SourceOssId = 300;
    private const long ThumbnailOssId = 900;

    [Fact]
    public void 区间包含的引用应绑定到可见分块()
    {
        var chunks = new List<TextChunk>
        {
            Chunk(0, 0, 5, "前文"),
            Chunk(1, 5, 12, "图形说明"),
            Chunk(2, 12, 20, "后文"),
        };
        var refs = new[] { Reference(5, 11) };

        var result = AiKnowledgeMediaRefBinder.Apply(refs, chunks);

        Assert.Null(result[0].MediaRefsJson);
        Assert.NotNull(result[1].MediaRefsJson);
        Assert.Null(result[2].MediaRefsJson);
        var bound = Deserialize(result[1].MediaRefsJson!);
        var reference = Assert.Single(bound);
        Assert.Equal(SourceOssId, reference.SourceOssId);
        Assert.Equal(ThumbnailOssId, reference.ThumbnailOssId);
        Assert.Equal((5, 11), (reference.StartPosition, reference.EndPosition));
    }

    [Fact]
    public void 隐藏父行不得携带媒体引用()
    {
        var chunks = new List<TextChunk>
        {
            Chunk(0, 0, 10, "父块", isVisible: false),
            Chunk(1, 0, 5, "子块一"),
            Chunk(2, 5, 10, "子块二"),
        };
        var refs = new[] { Reference(0, 4) };

        var result = AiKnowledgeMediaRefBinder.Apply(refs, chunks);

        Assert.Null(result[0].MediaRefsJson);
        Assert.NotNull(result[1].MediaRefsJson);
        Assert.Null(result[2].MediaRefsJson);
    }

    [Fact]
    public void 区间不相交的引用不绑定()
    {
        var chunks = new List<TextChunk> { Chunk(0, 0, 5, "正文") };
        var refs = new[] { Reference(5, 9) };

        var result = AiKnowledgeMediaRefBinder.Apply(refs, chunks);

        Assert.Null(result[0].MediaRefsJson);
    }

    [Fact]
    public void 同一分块多条引用应按锚点顺序序列化且受列宽约束()
    {
        var chunks = new List<TextChunk> { Chunk(0, 0, 1_000, "长正文") };
        var refs = Enumerable.Range(0, 30)
            .Select(index => new DocumentMediaRef(SourceOssId + index, 1, index * 10, index * 10 + 5,
                new string('锚', 100), ThumbnailOssId))
            .ToArray();

        var result = AiKnowledgeMediaRefBinder.Apply(refs, chunks);

        var json = result[0].MediaRefsJson!;
        Assert.True(json.Length <= 8_000);
        var bound = Deserialize(json);
        Assert.True(bound.Count > 1);
        Assert.Equal(bound.Select(reference => reference.StartPosition), bound.Select(reference => reference.StartPosition).Order());
    }

    [Fact]
    public void 无引用时原样返回分块()
    {
        IReadOnlyList<TextChunk> chunks = new List<TextChunk> { Chunk(0, 0, 5, "正文") };

        var result = AiKnowledgeMediaRefBinder.Apply(null, chunks);

        Assert.Same(chunks[0], result[0]);
    }

    private static TextChunk Chunk(int index, int start, int end, string text, bool isVisible = true)
        => new()
        {
            Text = text,
            ChunkIndex = index,
            StartPosition = start,
            EndPosition = end,
            IsVisible = isVisible,
        };

    private static DocumentMediaRef Reference(int start, int end, int page = 1)
        => new(SourceOssId, page, start, end, "图形说明", ThumbnailOssId);

    private static List<DocumentMediaRef> Deserialize(string json)
        => JsonSerializer.Deserialize<List<DocumentMediaRef>>(json, JsonDefaults.Storage)!;
}
