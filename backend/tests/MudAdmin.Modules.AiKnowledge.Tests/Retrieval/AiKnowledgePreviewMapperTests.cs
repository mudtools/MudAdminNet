using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Dtos;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 预览投影：多模态引用从块级 JSON 还原为展示项，非法列值降级不阻断预览。
/// </summary>
public sealed class AiKnowledgePreviewMapperTests
{
    private const long ChunkId = 300;

    [Fact]
    public async Task 媒体引用应随预览项输出定位与缩略图对象()
    {
        var mediaJson =
            """[{"sourceOssId":700,"page":1,"startPosition":0,"endPosition":4,"anchorText":"图形说明","thumbnailOssId":900}]""";
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListReadyCitationRowsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeCitationRow(ChunkId, 100, 200, 1, "图形说明", "文件.pdf", "DOC-1",
                "知识库", 3, 0, 4, null, 1, null, MediaRefsJson: mediaJson)]);

        var items = await MapAsync(readStore);

        var media = Assert.Single(Assert.Single(items).Media!);
        Assert.Equal(700, media.SourceOssId);
        Assert.Equal(1, media.Page);
        Assert.Equal(0, media.StartPosition);
        Assert.Equal(4, media.EndPosition);
        Assert.Equal(900, media.ThumbnailOssId);
    }

    [Fact]
    public async Task 非法媒体JSON应按无媒体降级且不抛出()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListReadyCitationRowsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeCitationRow(ChunkId, 100, 200, 1, "正文", "文件.txt", "DOC-1",
                "知识库", 3, 0, 2, null, null, null, MediaRefsJson: "{截断的非法 JSON")]);

        var items = await MapAsync(readStore);

        Assert.Null(Assert.Single(items).Media);
    }

    [Fact]
    public async Task 无媒体引用的块不应产出媒体字段()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListReadyCitationRowsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeCitationRow(ChunkId, 100, 200, 1, "正文", "文件.txt", "DOC-1",
                "知识库", 3, 0, 2, null, null, null)]);

        var items = await MapAsync(readStore);

        Assert.Null(Assert.Single(items).Media);
    }

    private static async Task<IReadOnlyList<AiKnowledgePreviewItem>> MapAsync(
        IAiKnowledgeRetrievalReadStore readStore)
    {
        var result = new AiKnowledgeRetrievalResult([],
        [
            new AiChatCitation(100, "知识库", 200, "文件.pdf", ChunkId, 1, "图形说明", 0.9),
        ]);
        return await new AiKnowledgePreviewMapper(readStore).MapAsync(result, "图形", null, default);
    }
}
