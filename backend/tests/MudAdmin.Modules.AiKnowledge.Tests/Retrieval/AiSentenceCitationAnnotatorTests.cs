using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 句级引用归因（FR-E.1 / ALG-5）：分句保代码块、短句丢弃、阈值递减、每句上限、
/// 显式 marker 优先、超长答案与失败降级。
/// </summary>
public sealed class AiSentenceCitationAnnotatorTests
{
    private const long KnowledgeId = 100;
    private const string ModelKey = "emb";

    [Fact]
    public async Task 关闭开关时原样返回且不访问读库与嵌入()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        var embedding = Substitute.For<IEmbeddingClient>();
        var annotator = Create(readStore, embedding, enabled: false);

        var result = await annotator.AnnotateAsync(Request("甲类方案适用于大型场景。"));

        Assert.Equal("甲类方案适用于大型场景。", result);
        await readStore.DidNotReceiveWithAnyArgs()
            .ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        await embedding.DidNotReceiveWithAnyArgs()
            .EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 高相似句应挂接候选marker()
    {
        var readStore = ReadStore([10, 0], [0, 1]);
        var annotator = Create(readStore, SimilarityEmbedding(), enabled: true);

        var result = await annotator.AnnotateAsync(
            Request("甲类方案适用于大型场景。", Citation(10, "甲类")));

        Assert.Equal("甲类方案适用于大型场景。[ID:1]", result);
    }

    [Fact]
    public async Task 低相关与短句不应挂接()
    {
        var annotator = Create(ReadStore([10, 0]), SimilarityEmbedding(), enabled: true);

        var result = await annotator.AnnotateAsync(
            Request("无关内容没有任何关联。甲。", Citation(10, "甲类")));

        Assert.Equal("无关内容没有任何关联。甲。", result);
    }

    [Fact]
    public async Task 单句最多挂接四条并按注入顺序输出()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, ReadOnlyMemory<float>>
            {
                [10] = new float[] { 1, 0 },
                [11] = new float[] { 1, 0 },
                [12] = new float[] { 1, 0 },
                [13] = new float[] { 1, 0 }
            });
        readStore.ListEmbeddingTargetsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new(KnowledgeId, ModelKey)]);
        var annotator = Create(readStore, SimilarityEmbedding(), enabled: true);

        var result = await annotator.AnnotateAsync(Request(
            "甲类方案适用于大型场景。",
            Citation(10, "甲类"), Citation(11, "甲类"), Citation(12, "甲类"), Citation(13, "甲类")));

        Assert.Equal("甲类方案适用于大型场景。[ID:1][ID:2][ID:3][ID:4]", result);
    }

    [Fact]
    public async Task 阈值递减应在下探轮命中中等相似候选()
    {
        // 余弦 0.56：首轮 0.63 不命中，次轮 0.504 命中
        var readStore = ReadStore([0.56f, 0.828f]);
        var annotator = Create(readStore, SimilarityEmbedding(), enabled: true);

        var result = await annotator.AnnotateAsync(
            Request("甲类方案适用于大型场景。", Citation(10, "甲类")));

        Assert.Equal("甲类方案适用于大型场景。[ID:1]", result);
    }

    [Fact]
    public async Task 句内含显式marker时以显式为准不再补自动marker()
    {
        var readStore = ReadStore([10, 0], [11, 0]);
        var annotator = Create(readStore, SimilarityEmbedding(), enabled: true);

        var result = await annotator.AnnotateAsync(
            Request("甲类方案见[ID:2]，请参考。", Citation(10, "甲类"), Citation(11, "甲类")));

        Assert.Equal("甲类方案见[ID:2]，请参考。", result);
    }

    [Fact]
    public async Task 代码围栏内的句子不得被拆分或插入标记()
    {
        var annotator = Create(ReadStore([10, 0]), SimilarityEmbedding(), enabled: true);
        var answer = "```\n甲类方案适用于大型场景。\n```";

        var result = await annotator.AnnotateAsync(Request(answer, Citation(10, "甲类")));

        Assert.Equal(answer, result);
    }

    [Fact]
    public async Task 超过长度上限的答案不启用归因()
    {
        var embedding = SimilarityEmbedding();
        var annotator = Create(ReadStore([10, 0]), embedding, enabled: true, maxAnswerChars: 8);

        var result = await annotator.AnnotateAsync(
            Request("甲类方案适用于大型场景长文本。", Citation(10, "甲类")));

        Assert.Equal("甲类方案适用于大型场景长文本。", result);
        await embedding.DidNotReceiveWithAnyArgs()
            .EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 嵌入失败应降级为原文()
    {
        var embedding = Substitute.For<IEmbeddingClient>();
        embedding.EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>())
            .Returns<AiEmbeddingResult>(_ => throw new InvalidOperationException("embed down"));
        var annotator = Create(ReadStore([10, 0]), embedding, enabled: true);

        var result = await annotator.AnnotateAsync(
            Request("甲类方案适用于大型场景。", Citation(10, "甲类")));

        Assert.Equal("甲类方案适用于大型场景。", result);
    }

    private static AiSentenceCitationAnnotator Create(IAiKnowledgeRetrievalReadStore readStore,
        IEmbeddingClient embedding, bool enabled, int maxAnswerChars = 8_000)
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Rag = new AiRagOptions
            {
                SentenceCitationEnabled = enabled,
                SentenceCitationMaxAnswerChars = maxAnswerChars
            }
        });
        return new AiSentenceCitationAnnotator(readStore, embedding, options,
            NullLogger<AiSentenceCitationAnnotator>.Instance);
    }

    private static AiSentenceCitationRequest Request(string answer,
        params AiChatCitation[] citations)
        => new(7, answer, citations);

    private static AiChatCitation Citation(long chunkId, string snippet)
        => new(KnowledgeId, "测试库", 200, "文件.txt", chunkId, (int)chunkId, snippet, 0.9, "DOC-1");

    /// <summary>按文本映射句向量：含「甲」→ [1,0]，其余 → [0,0]。</summary>
    private static IEmbeddingClient SimilarityEmbedding()
    {
        var embedding = Substitute.For<IEmbeddingClient>();
        embedding.EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var inputs = callInfo.Arg<IReadOnlyList<string>>();
                return new AiEmbeddingResult(ModelKey, 2,
                    inputs.Select(text => (ReadOnlyMemory<float>)(text.Contains('甲')
                        ? new float[] { 1, 0 }
                        : new float[] { 0, 0 })).ToList());
            });
        return embedding;
    }

    /// <summary>构造候选向量读库：第二个参数存在时作为第二个候选向量。</summary>
    private static IAiKnowledgeRetrievalReadStore ReadStore(params float[][] vectors)
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        var map = new Dictionary<long, ReadOnlyMemory<float>>();
        for (var i = 0; i < vectors.Length; i++)
        {
            map[(long)(10 + i)] = vectors[i];
        }

        readStore.ListChunkVectorsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(map);
        readStore.ListEmbeddingTargetsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new(KnowledgeId, ModelKey)]);
        return readStore;
    }
}
