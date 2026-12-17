using Microsoft.Extensions.Options;

using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Domain;

/// <summary>
/// 知识库级分块<b>数值</b>覆盖：取值域/配对规则、实体变更判定与分块器生效口径。
/// <para>
/// 覆盖范围只有 <c>ChunkTargetChars</c> / <c>ChunkOverlapChars</c>，策略仍取全局值（ 裁定）；
/// 这里同时守住"覆盖后父子块不会反转"这条容易被忽略的连带不变量。
/// </para>
/// </summary>
public sealed class AiKnowledgeChunkSizingTests
{
    private const int GlobalTarget = 500;
    private const int GlobalOverlap = 80;

    [Fact]
    public void 未配置覆盖时应原样返回全局值()
    {
        var (target, overlap) = AiKnowledgeChunkSizing.Resolve(null, null, GlobalTarget, GlobalOverlap);

        Assert.Equal(GlobalTarget, target);
        Assert.Equal(GlobalOverlap, overlap);
    }

    [Fact]
    public void 覆盖值应替换对应的全局值()
    {
        var (target, overlap) = AiKnowledgeChunkSizing.Resolve(200, 0, GlobalTarget, GlobalOverlap);

        Assert.Equal(200, target);
        Assert.Equal(0, overlap);
    }

    [Theory]
    [InlineData(AiKnowledgeChunkSizing.MinTargetChars - 1)]
    [InlineData(AiKnowledgeChunkSizing.MaxTargetChars + 1)]
    public void 目标字符数越界应被拒绝(int targetChars)
    {
        var exception = Assert.Throws<DomainException>(() =>
            AiKnowledgeChunkSizing.Resolve(targetChars, null, GlobalTarget, GlobalOverlap));

        Assert.Contains("分块目标字符数", exception.Message);
    }

    [Fact]
    public void 负数重叠应被拒绝()
    {
        Assert.Throws<DomainException>(() => AiKnowledgeChunkSizing.Resolve(null, -1, GlobalTarget, GlobalOverlap));
    }

    [Fact]
    public void 重叠不小于生效目标应被拒绝()
    {
        // 两个都覆盖：直接比较覆盖值。
        Assert.Throws<DomainException>(() => AiKnowledgeChunkSizing.Resolve(200, 200, GlobalTarget, GlobalOverlap));
        // 只覆盖目标：重叠仍取全局值，必须与覆盖后的目标一起比较（单独校验覆盖值会漏掉这一类）。
        Assert.Throws<DomainException>(() => AiKnowledgeChunkSizing.Resolve(60, null, GlobalTarget, GlobalOverlap));
        // 只覆盖重叠：目标仍取全局值。
        Assert.Throws<DomainException>(() => AiKnowledgeChunkSizing.Resolve(null, 600, GlobalTarget, GlobalOverlap));
    }

    [Fact]
    public void 重叠恰好为目标一半应被接受()
    {
        var (target, overlap) = AiKnowledgeChunkSizing.Resolve(200, 100, GlobalTarget, GlobalOverlap);

        Assert.Equal(200, target);
        Assert.Equal(100, overlap);
    }

    [Fact]
    public void 重叠超过目标一半应被拒绝()
    {
        var exception = Assert.Throws<DomainException>(() =>
            AiKnowledgeChunkSizing.Resolve(200, 101, GlobalTarget, GlobalOverlap));

        Assert.Contains("分块重叠字符数", exception.Message);
        Assert.Contains("一半", exception.Message);
    }

    [Fact]
    public void 写入前校验也应按同一套重叠护栏拒绝()
    {
        Assert.Throws<DomainException>(() =>
            AiKnowledgeChunkSizing.EnsureValid(null, 300, GlobalTarget, GlobalOverlap));
    }

    [Fact]
    public void 实体应报告分块数值是否发生变化()
    {
        var knowledge = AiKnowledgeRow.Create("知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");

        Assert.False(knowledge.ChangeChunkSizing(null, null));
        Assert.True(knowledge.ChangeChunkSizing(300, 30));
        Assert.Equal(300, knowledge.ChunkTargetChars);
        Assert.Equal(30, knowledge.ChunkOverlapChars);
        Assert.False(knowledge.ChangeChunkSizing(300, 30));
        Assert.True(knowledge.ChangeChunkSizing(null, null));
        Assert.Null(knowledge.ChunkTargetChars);
        Assert.Null(knowledge.ChunkOverlapChars);
    }

    [Fact]
    public void 分块器应按知识库覆盖值切分()
    {
        var chunker = CreateChunker(new AiRagOptions { ChunkTargetChars = GlobalTarget, ChunkOverlapChars = 0 });
        var text = new string('a', 1000);

        Assert.Equal(2, chunker.Chunk(new ChunkRequest([], text)).Count);
        Assert.Equal(5, chunker.Chunk(new ChunkRequest([], text),
            new ChunkPolicy { Sizing = new ChunkSizingOverride(200, 0) }).Count);
    }

    [Fact]
    public void 语义句拆分上限应与覆盖后的分块目标一致()
    {
        var chunker = CreateChunker(new AiRagOptions { ChunkTargetChars = GlobalTarget, ChunkOverlapChars = 0 });
        var text = new string('a', 300);

        Assert.Single(chunker.SplitSentences(text));
        var spans = chunker.SplitSentences(text, new ChunkSizingOverride(100, 0));

        Assert.Equal(3, spans.Count);
        Assert.All(spans, span => Assert.True(span.Text.Length <= 100));
    }

    [Fact]
    public void 父子分块下隐藏父行应始终不小于生效的子块目标()
    {
        // 全局目标 100 / 父块 300；知识库把目标覆盖到 800 后，父块若仍按全局目标计算就会小于子块。
        var chunker = CreateChunker(new AiRagOptions
        {
            ParentChildEnabled = true,
            ChunkTargetChars = 100,
            ChunkOverlapChars = 0,
            ParentChunkTargetChars = 300
        });
        var text = new string('a', 2000);

        var chunks = chunker.Chunk(new ChunkRequest([], text),
            new ChunkPolicy { Sizing = new ChunkSizingOverride(800, 0) });

        var hidden = chunks.Where(chunk => !chunk.IsVisible).ToArray();
        var visible = chunks.Where(chunk => chunk.IsVisible).ToArray();
        Assert.NotEmpty(hidden);
        Assert.NotEmpty(visible);
        Assert.All(hidden, chunk => Assert.True(chunk.Text.Length <= 801));
        Assert.All(visible, chunk => Assert.True(chunk.Text.Length <= 800));
        var visibleKeys = visible.Select(chunk => chunk.ParentKey).ToHashSet();
        Assert.All(hidden, chunk => Assert.Contains(chunk.ParentKey, visibleKeys));
        // 父行按生效目标（而非全局 ParentChunkTargetChars=300）切，说明覆盖值同样抬高了父块上限。
        Assert.Contains(hidden, chunk => chunk.Text.Length > 300);
    }

    [Fact]
    public void 非法覆盖值应让分块直接失败而不是静默按全局值切()
    {
        var chunker = CreateChunker(new AiRagOptions { ChunkTargetChars = GlobalTarget, ChunkOverlapChars = 0 });

        Assert.Throws<DomainException>(() =>
            chunker.Chunk(new ChunkRequest([], new string('a', 100)),
                new ChunkPolicy { Sizing = new ChunkSizingOverride(100, 100) }));
    }

    private static KnowledgeChunker CreateChunker(AiRagOptions rag) => new(Options.Create(rag));
}
