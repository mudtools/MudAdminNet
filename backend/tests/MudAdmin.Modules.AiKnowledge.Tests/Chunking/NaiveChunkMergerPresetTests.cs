using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

public sealed class NaiveChunkMergerPresetTests
{
    [Fact]
    public void 分组在达到阈值或突破硬上限时开新块()
    {
        // 三个片段各 3 字符，片段间隔一个字符：实际区间 [0,3] [4,7] [8,11]。
        TextSpan[] parts = [new(0, 3), new(4, 7), new(8, 11)];

        var groups = NaiveChunkMerger.Group(parts, target: 6, overlapChars: 0);

        Assert.Equal(3, groups.Count);
        Assert.All(groups, group => Assert.False(group.Oversized));
        Assert.Equal(new TextSpan(0, 3), groups[0].Span);
        Assert.Equal(new TextSpan(4, 7), groups[1].Span);
        Assert.Equal(new TextSpan(8, 11), groups[2].Span);
    }

    [Fact]
    public void 目标足够大时相邻片段合并为一组()
    {
        TextSpan[] parts = [new(0, 3), new(4, 7), new(8, 11)];

        var groups = NaiveChunkMerger.Group(parts, target: 7, overlapChars: 0);

        Assert.Equal(2, groups.Count);
        Assert.Equal(new TextSpan(0, 7), groups[0].Span);
    }

    [Fact]
    public void 重叠会降低分组阈值()
    {
        TextSpan[] parts = [new(0, 9), new(10, 12)];

        var withoutOverlap = NaiveChunkMerger.Group(parts, target: 12, overlapChars: 0);
        var withOverlap = NaiveChunkMerger.Group(parts, target: 12, overlapChars: 4);

        Assert.Single(withoutOverlap);
        // 阈值降为 8：首段 9 字符已超过阈值，第二段必须另起一块。
        Assert.Equal(2, withOverlap.Count);
    }

    [Fact]
    public void one预设整文件一块()
    {
        var chunker = CreateChunker(new AiRagOptions { ChunkTargetChars = 20, ChunkOverlapChars = 0 });
        var text = string.Concat(Enumerable.Repeat("整文件内容。", 20));

        var chunks = chunker.Chunk(new ChunkRequest([], text),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.One });

        Assert.Single(chunks);
        Assert.Equal(text, chunks[0].Text);
    }

    [Fact]
    public void presentation预设按页成块并继承页码()
    {
        var chunker = CreateChunker(new AiRagOptions { ChunkTargetChars = 8, ChunkOverlapChars = 0 });
        var text = "第一页内容\n第二页内容";
        DocumentSection[] sections =
        [
            new("第一页内容", null, null, 1),
            new("第二页内容", null, null, 2),
        ];

        var chunks = chunker.Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Presentation });

        Assert.Equal(2, chunks.Count);
        Assert.Equal(1, chunks[0].Page);
        Assert.Equal(2, chunks[1].Page);
        Assert.Equal("第一页内容", chunks[0].Text);
        Assert.Equal("第二页内容", chunks[1].Text);
    }

    [Fact]
    public void 短文档预设通用短路为单块()
    {
        var chunker = CreateChunker(new AiRagOptions { ChunkTargetChars = 100, ChunkOverlapChars = 0 });

        var chunks = chunker.Chunk(new ChunkRequest([], "很短的一段公告。"),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Paper });

        Assert.Single(chunks);
        Assert.Equal("很短的一段公告。", chunks[0].Text);
    }

    [Fact]
    public void 重叠百分比经目标一半护栏收敛()
    {
        var chunker = CreateChunker(new AiRagOptions { ChunkTargetChars = 100, ChunkOverlapChars = 40 });
        var text = string.Concat(Enumerable.Repeat("甲乙丙丁戊己庚辛壬癸。", 30));

        var chunks = chunker.Chunk(new ChunkRequest([], text), new ChunkPolicy { OverlapPercent = 50 });

        Assert.True(chunks.Count > 1);
        foreach (var chunk in chunks.Skip(1))
        {
            Assert.True(chunk.PrefixText.Length <= 50);
        }
    }

    [Fact]
    public void 未知预设由领域对象拒绝()
    {
        var knowledge = AiKnowledgeEntity.Create("库", null, "embedding", 7, $"T{Guid.NewGuid():N}");

        Assert.Throws<MudAdmin.SharedKernel.Exceptions.DomainException>(() =>
        {
            knowledge.ChangeChunkingPreset("unknown");
        });
    }

    [Fact]
    public void presentation预设单页超软上限应写注记并标注页码()
    {
        var chunker = CreateChunker(new AiRagOptions
        {
            ChunkTargetChars = 8,
            ChunkOverlapChars = 0,
            PageChunkSoftLimit = 10
        });
        var bigPage = new string('甲', 20);
        DocumentSection[] sections =
        [
            new(bigPage, null, null, 1),
            new("第二页", null, null, 2),
        ];
        var text = string.Join("\n", sections.Select(section => section.Text));
        var notes = new List<string>();

        var chunks = chunker.Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Presentation }, notes);

        Assert.True(chunks.Count > 2);
        var note = Assert.Single(notes);
        Assert.Contains("第 1 页", note, StringComparison.Ordinal);
        Assert.DoesNotContain("第 2 页", note, StringComparison.Ordinal);
        Assert.Contains("10", note, StringComparison.Ordinal);
    }

    [Fact]
    public void presentation预设软上限为零时不写注记()
    {
        var chunker = CreateChunker(new AiRagOptions
        {
            ChunkTargetChars = 8,
            ChunkOverlapChars = 0,
            PageChunkSoftLimit = 0
        });
        DocumentSection[] sections = [new(new string('甲', 20), null, null, 1)];
        var notes = new List<string>();

        chunker.Chunk(new ChunkRequest(sections, sections[0].Text),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Presentation }, notes);

        Assert.Empty(notes);
    }

    [Fact]
    public void 非演示预设不产出单页密度注记()
    {
        var chunker = CreateChunker(new AiRagOptions
        {
            ChunkTargetChars = 8,
            ChunkOverlapChars = 0,
            PageChunkSoftLimit = 1
        });
        var notes = new List<string>();

        chunker.Chunk(new ChunkRequest([], new string('甲', 60)),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Paper }, notes);

        Assert.Empty(notes);
    }

    private static KnowledgeChunker CreateChunker(AiRagOptions options)
        => new(Options.Create(options));
}
