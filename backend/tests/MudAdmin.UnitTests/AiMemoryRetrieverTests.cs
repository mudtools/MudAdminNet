using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Ai.Memory;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests;

/// <summary>
/// 记忆召回（docs/PRD/AI能力完善方案.md FR-1）：
/// 开关/短查询短路、无向量关键词退化、阈值过滤、TopN 与失败降级。
/// </summary>
public sealed class AiMemoryRetrieverTests
{
    private const long UserId = 9;

    private static readonly float[] QueryVector = [1f, 0f];

    private static AiAgentMemoryRetriever Build(AiMemoryOptions memory, IAiAgentMemoryStore store,
        IAiMemoryEmbeddingProvider? embedding = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions { Memory = memory });
        var provider = embedding ?? Substitute.For<IAiMemoryEmbeddingProvider>();
        if (embedding is null)
        {
            // NSubstitute 会为 IReadOnlyList<float> 自动生成替身，显式声明“无向量”以走关键词退化
            provider.TryEmbedQueryAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns((IReadOnlyList<float>?)null);
        }
        return new AiAgentMemoryRetriever(store, provider,
            monitor, TimeProvider.System, NullLogger<AiAgentMemoryRetriever>.Instance);
    }

    private static SysAiAgentMemory Memory(long id, string content, string? keywords, int importance,
        string? embedding = null)
        => new()
        {
            Id = id,
            UserId = UserId,
            MemoryType = AiMemoryTypes.Fact,
            Content = content,
            Keywords = keywords,
            Importance = importance,
            Embedding = embedding
        };

    private static AiMemoryRecallRequest Request(string query, int topN = 3, double minScore = 0.55)
        => new(UserId, null, query, topN, minScore);

    [Fact]
    public async Task 关闭记忆时直接返回空且不读存储()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        var retriever = Build(new AiMemoryOptions { Enabled = false }, store);

        var result = await retriever.RecallAsync(Request("请介绍一下这个项目"));

        Assert.Empty(result);
        await store.DidNotReceive().LoadActiveAsync(
            Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 短查询不召回()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        var retriever = Build(new AiMemoryOptions { Enabled = true }, store);

        Assert.Empty(await retriever.RecallAsync(Request("你好")));
    }

    [Fact]
    public async Task 无向量时按正文关键词召回并加权重要度()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.LoadActiveAsync(UserId, null, Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns([Memory(1, "用户偏好回答先给结论", null, 10),
                Memory(2, "与主题无关的内容", null, 0)]);
        var retriever = Build(new AiMemoryOptions { Enabled = true }, store);

        var result = await retriever.RecallAsync(Request("回答先给结论"));

        var hit = Assert.Single(result);
        Assert.Equal(1, hit.Id);
        Assert.Equal(1 * 0.7 + 1.0 * 0.3, hit.Score, 3);
    }

    [Fact]
    public async Task 关键词命中但低于阈值应过滤()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.LoadActiveAsync(UserId, null, Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns([Memory(1, "无关正文", "回答风格", 0)]);
        var retriever = Build(new AiMemoryOptions { Enabled = true }, store);

        // 关键词命中 0.8×0.7 + 0×0.3 = 0.56，仅高于 0.55 才可见
        Assert.Single(await retriever.RecallAsync(Request("回答风格", minScore: 0.55)));
        Assert.Empty(await retriever.RecallAsync(Request("回答风格", minScore: 0.6)));
    }

    [Fact]
    public async Task 有向量时按余弦排序并截断TopN()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.LoadActiveAsync(UserId, null, Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns([
                Memory(1, "甲", null, 0, "[1,0]"),
                Memory(2, "乙", null, 0, "[0,1]"),
                Memory(3, "丙", null, 0, "[1,0]")
            ]);
        var embedding = Substitute.For<IAiMemoryEmbeddingProvider>();
        embedding.TryEmbedQueryAsync("任意查询内容", Arg.Any<CancellationToken>())
            .Returns(QueryVector);
        var retriever = Build(new AiMemoryOptions { Enabled = true }, store, embedding);

        var result = await retriever.RecallAsync(Request("任意查询内容", topN: 1));

        var hit = Assert.Single(result);
        Assert.Equal(1, hit.Id);
        Assert.Equal(1 * 0.7, hit.Score, 3);
    }

    [Fact]
    public async Task 存储异常应降级为空()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.LoadActiveAsync(UserId, null, Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<SysAiAgentMemory>>>(_ => throw new InvalidOperationException("db down"));
        var retriever = Build(new AiMemoryOptions { Enabled = true }, store);

        Assert.Empty(await retriever.RecallAsync(Request("请介绍一下这个项目")));
    }
}
