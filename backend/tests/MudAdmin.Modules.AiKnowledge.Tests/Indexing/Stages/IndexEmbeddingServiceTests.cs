using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexEmbeddingServiceTests
{
    private const string ModelKey = "embedding";
    private static readonly string[] ExpectedFirstTexts = ["a", "b"];
    private static readonly string[] ExpectedSecondTexts = ["c"];
    private static readonly string[] ExpectedRemainingTexts = ["b"];
    private readonly IEmbeddingClient _client = Substitute.For<IEmbeddingClient>();
    private readonly IAiModelCatalog _modelCatalog = Substitute.For<IAiModelCatalog>();

    [Fact]
    public async Task 模型缺失或停用时应拒绝()
    {
        _modelCatalog.FindAsync(ModelKey, Arg.Any<CancellationToken>()).Returns((AiModelCatalogItem?)null);
        var service = CreateService();

        var missing = await Assert.ThrowsAsync<ServiceException>(() =>
            service.ResolveModelAsync(ModelKey, CancellationToken.None));
        Assert.Contains("不存在", missing.Message);

        _modelCatalog.FindAsync(ModelKey, Arg.Any<CancellationToken>()).Returns(
            new AiModelCatalogItem(1, ModelKey, "Embedding", AiModelTypes.Embedding, false, false, 60, 2));
        var disabled = await Assert.ThrowsAsync<ServiceException>(() =>
            service.ResolveModelAsync(ModelKey, CancellationToken.None));
        Assert.Contains("未启用", disabled.Message);
    }

    [Fact]
    public async Task 批量嵌入应按批次调用回调并在最后写回缓存()
    {
        var cache = Substitute.For<IEmbeddingCache>();
        cache.GetManyAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, ReadOnlyMemory<float>>>(
                new Dictionary<string, ReadOnlyMemory<float>>()));
        _client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var texts = call.ArgAt<IReadOnlyList<string>>(1);
                return new AiEmbeddingResult(ModelKey, 2,
                    texts.Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 }).ToArray());
            });
        var service = CreateService(cache);
        var batches = new List<(int Done, int Total)>();

        var vectors = await service.EmbedTextsAsync(Model(MaxDimension: 2), ModelKey, ["a", "b", "c"], 2,
            (done, total, _) =>
            {
                batches.Add((done, total));
                return Task.CompletedTask;
            }, CancellationToken.None);

        Assert.Equal(3, vectors.Count);
        await _client.Received(1).EmbedAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(texts =>
            texts.SequenceEqual(ExpectedFirstTexts)), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
        await _client.Received(1).EmbedAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(texts =>
            texts.SequenceEqual(ExpectedSecondTexts)), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
        Assert.Equal([(1, 2), (2, 2)], batches);
        await cache.Received(1).SetManyAsync(ModelKey, Arg.Is<IReadOnlyDictionary<string, ReadOnlyMemory<float>>>(
            map => map.Count == 3), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 缓存维度不符应按未命中处理并只嵌入缺失项()
    {
        var cache = Substitute.For<IEmbeddingCache>();
        cache.GetManyAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, ReadOnlyMemory<float>>>(
                new Dictionary<string, ReadOnlyMemory<float>>
                {
                    ["a"] = new ReadOnlyMemory<float>(new float[] { 1, 0 }),
                    ["b"] = new ReadOnlyMemory<float>(new float[] { 1, 0, 0 })
                }));
        _client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new AiEmbeddingResult(ModelKey, 2,
                call.ArgAt<IReadOnlyList<string>>(1).Select(_ => (ReadOnlyMemory<float>)new float[] { 0, 1 })
                    .ToArray()));
        var service = CreateService(cache);

        var vectors = await service.EmbedTextsAsync(Model(MaxDimension: 2), ModelKey, ["a", "b"], 10, null,
            CancellationToken.None);

        Assert.Equal(new float[] { 1, 0 }, vectors[0].ToArray());
        Assert.Equal(new float[] { 0, 1 }, vectors[1].ToArray());
        await _client.Received(1).EmbedAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(texts =>
            texts.SequenceEqual(ExpectedRemainingTexts)), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 嵌入返回维度与模型不一致应抛出业务异常()
    {
        _client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(new AiEmbeddingResult(ModelKey, 2, [new ReadOnlyMemory<float>(new float[] { 1, 0, 0 })]));
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            service.EmbedTextsAsync(Model(MaxDimension: 2), ModelKey, ["a"], 10, null, CancellationToken.None));
        Assert.Contains("维度", exception.Message);
    }

    [Fact]
    public async Task 文件名权重为零应直接返回内容向量()
    {
        var service = CreateService(rag: new AiRagOptions { FileNameEmbdWeight = 0 });
        var content = new ReadOnlyMemory<float>[] { new float[] { 1, 0 } };

        var merged = await service.ApplyFileNameWeightAsync(Model(MaxDimension: 2), ModelKey, "文件.txt", content,
            10, CancellationToken.None);

        Assert.Same(content, merged);
        await _client.DidNotReceive().EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文件名向量应命中缓存并按权重混合()
    {
        var cache = Substitute.For<IEmbeddingCache>();
        cache.GetManyAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(keys =>
                keys.Count == 1 && keys[0] == "__mud_filename__:文件.txt"), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, ReadOnlyMemory<float>>>(
                new Dictionary<string, ReadOnlyMemory<float>>
                {
                    ["__mud_filename__:文件.txt"] = new ReadOnlyMemory<float>(new float[] { 0, 1 })
                }));
        var service = CreateService(cache, new AiRagOptions { FileNameEmbdWeight = 0.25 });
        var content = new ReadOnlyMemory<float>[] { new float[] { 1, 0 } };

        var merged = await service.ApplyFileNameWeightAsync(Model(MaxDimension: 2), ModelKey, "文件.txt", content,
            10, CancellationToken.None);

        await _client.DidNotReceive().EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
        Assert.Equal(0.75f, merged[0].Span[0], 5);
        Assert.Equal(0.25f, merged[0].Span[1], 5);
    }

    [Fact]
    public async Task 内容向量为空时应直接返回空集合()
    {
        var service = CreateService(rag: new AiRagOptions { FileNameEmbdWeight = 0.5 });
        IReadOnlyList<ReadOnlyMemory<float>> content = [];

        var merged = await service.ApplyFileNameWeightAsync(Model(MaxDimension: 2), ModelKey, "文件.txt", content,
            10, CancellationToken.None);

        Assert.Same(content, merged);
        await _client.DidNotReceive().EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 批次因超窗被拒时应逐块收缩重发而非整批失败()
    {
        var longText = new string('长', 64);
        _client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var inputs = call.ArgAt<IReadOnlyList<string>>(1);
                if (inputs.Any(text => text.Length > 32))
                {
                    throw new ServiceException("input is too long for model context length");
                }
                return new AiEmbeddingResult(ModelKey, 2,
                    inputs.Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 }).ToArray());
            });
        var service = CreateService();
        var notes = new List<string>();

        var vectors = await service.EmbedTextsAsync(Model(MaxDimension: 2), ModelKey, ["a", longText], 4, null,
            CancellationToken.None, budget: new EmbeddingBudget(10, TimeSpan.FromMinutes(5)),
            onDegraded: notes.Add);

        Assert.False(vectors[0].IsEmpty);
        Assert.False(vectors[1].IsEmpty);
        var note = Assert.Single(notes);
        Assert.Contains("截断", note);
        // 第一次按原文重发被拒，第二次按减半后的文本成功，未继续收缩到四分之一
        await _client.Received(1).EmbedAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(inputs =>
            inputs.Count == 1 && inputs[0].Length == longText.Length / 2), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>());
        await _client.DidNotReceive().EmbedAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(inputs =>
            inputs.Count == 1 && inputs[0].Length == longText.Length / 4), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 超窗收缩到下限仍失败应置空该块且不牵连文档()
    {
        _client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<AiEmbeddingResult>>(_ => throw new ServiceException("请 reduce the length of the input"));
        var service = CreateService();
        var notes = new List<string>();

        var vectors = await service.EmbedTextsAsync(Model(MaxDimension: 2), ModelKey, ["x"], 4, null,
            CancellationToken.None, budget: new EmbeddingBudget(10, TimeSpan.FromMinutes(5)),
            onDegraded: notes.Add);

        Assert.True(vectors[0].IsEmpty);
        Assert.Contains(notes, note => note.Contains("置空"));
    }

    [Fact]
    public async Task 嵌入块数预算耗尽后应停止派发并保留已完成向量()
    {
        _client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new AiEmbeddingResult(ModelKey, 2,
                call.ArgAt<IReadOnlyList<string>>(1).Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 })
                    .ToArray()));
        var service = CreateService();
        var notes = new List<string>();

        var vectors = await service.EmbedTextsAsync(Model(MaxDimension: 2), ModelKey, ["a", "b", "c"], 2, null,
            CancellationToken.None, budget: new EmbeddingBudget(1, TimeSpan.FromMinutes(5)),
            onDegraded: notes.Add);

        Assert.False(vectors[0].IsEmpty);
        Assert.True(vectors[1].IsEmpty);
        Assert.True(vectors[2].IsEmpty);
        Assert.Contains(notes, note => note.Contains("预算"));
        await _client.Received(1).EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 嵌入预算为零应视为不限制并完成全部向量()
    {
        _client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new AiEmbeddingResult(ModelKey, 2,
                call.ArgAt<IReadOnlyList<string>>(1).Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 })
                    .ToArray()));
        var service = CreateService();
        var notes = new List<string>();

        var vectors = await service.EmbedTextsAsync(Model(MaxDimension: 2), ModelKey, ["a", "b"], 2, null,
            CancellationToken.None, budget: new EmbeddingBudget(0, TimeSpan.Zero), onDegraded: notes.Add);

        Assert.All(vectors, vector => Assert.False(vector.IsEmpty));
        Assert.Empty(notes);
        await _client.Received(1).EmbedAsync(ModelKey, Arg.Is<IReadOnlyList<string>>(inputs =>
            inputs.Count == 2), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超窗异常不应降级而应直接抛出()
    {
        _client.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<AiEmbeddingResult>>(_ => throw new ServiceException("上游服务返回 500"));
        var service = CreateService();
        var notes = new List<string>();

        await Assert.ThrowsAsync<ServiceException>(() =>
            service.EmbedTextsAsync(Model(MaxDimension: 2), ModelKey, ["a", "b"], 2, null,
                CancellationToken.None, budget: new EmbeddingBudget(10, TimeSpan.FromMinutes(5)),
                onDegraded: notes.Add));

        Assert.Empty(notes);
    }

    private IndexEmbeddingService CreateService(IEmbeddingCache? cache = null, AiRagOptions? rag = null)
        => new(_client, _modelCatalog, cache is null ? [] : [cache], Options.Create(rag ?? new AiRagOptions()),
            NullLogger<IndexEmbeddingService>.Instance);

    private static AiModelCatalogItem Model(int MaxDimension)
        => new(1, ModelKey, "Embedding", AiModelTypes.Embedding, false, true, 60, MaxDimension);
}
