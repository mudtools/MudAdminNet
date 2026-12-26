using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// 分块参数模型：自定义分隔符、重叠百分比、子块分隔符、表格/图片上下文，
/// 以及新增预设的解析与 manual/DSL 占位拒绝。
/// </summary>
public sealed class ChunkingParameterModelTests
{
    [Fact]
    public void 自定义分隔符应替换内置默认表而不是追加()
    {
        // 文本只含 '#'：命中自定义分隔符时按 "#" 成片，未命中（默认表）时只能按长度硬切。
        var text = "AAAA##BBBB##CCCC";
        var options = new ChunkingOptions
        {
            TargetChars = 6,
            OverlapChars = 0,
            Delimiters = ["##"]
        };

        var chunks = new RecursiveChunkingStrategy().Chunk(text, options);

        Assert.Equal(["AAAA", "BBBB", "CCCC"], chunks.Select(chunk => chunk.Text));
    }

    [Fact]
    public void 空白项分隔符应被过滤且全空时回落默认表()
    {
        var options = new ChunkingOptions { Delimiters = ["", "。", null!] };

        var resolved = options.ResolveDelimiters(["\n"]);

        Assert.Equal(["。"], resolved);
        Assert.Equal(["\n"], new ChunkingOptions().ResolveDelimiters(["\n"]));
    }

    [Fact]
    public void 重叠百分比应同时换算字符域并优先于固定值()
    {
        // 目标 10、百分比 50 → 重叠 5；固定值 2 必须被覆盖。
        var options = new ChunkingOptions
        {
            TargetChars = 10,
            OverlapChars = 2,
            OverlappedPercent = 50
        };
        Assert.Equal(5, options.ResolveOverlapChars());

        var text = $"{new string('一', 6)}\n{new string('二', 6)}";
        var chunks = new RecursiveChunkingStrategy().Chunk(text, options with { Delimiters = ["\n"] });

        Assert.True(chunks.Count >= 2);
        Assert.Equal(new string('一', 5), chunks[1].PrefixText);
    }

    [Fact]
    public void 子块分隔符应在父子模式中独立生效()
    {
        var rag = new AiRagOptions
        {
            ParentChildEnabled = true,
            ParentChunkTargetChars = 40,
            ChunkTargetChars = 5,
            ChunkOverlapChars = 0,
            ChunkChildrenDelimiters = ["##"]
        };
        var chunker = new KnowledgeChunker(Options.Create(rag));
        // 每段 4 字符 > 目标 5 的一半，合并必然超限，因此自定义分隔符下应逐段成块；
        // 未配置子块分隔符时默认表无命中，只能按长度硬切出含分隔符的残片。
        var text = "AAAA##BBBB##CCCC";

        var chunks = chunker.Chunk(new ChunkRequest([], text));

        Assert.Contains(chunks, chunk => !chunk.IsVisible);
        var children = chunks.Where(chunk => chunk.IsVisible).ToArray();
        Assert.Equal(["AAAA", "BBBB", "CCCC"], children.Select(chunk => chunk.Text));
    }

    [Fact]
    public void 表格块应按配置携带前置正文上下文()
    {
        const string header = "| 编号 | 名称 |\n| --- | --- |";
        var table = $"{header}\n| 1 | 项目一 |\n| 2 | 项目二 |";
        var body = "本表为报销口径说明";
        var text = $"{body}\n{table}";
        var sections = new List<DocumentSection>
        {
            new(body),
            new(table, Kind: DocumentSectionKind.Table, Page: 1)
        };
        var rag = new AiRagOptions
        {
            ChunkTargetChars = 50,
            ChunkOverlapChars = 0,
            ParentChildEnabled = false,
            TableContextSize = 20
        };

        var chunks = new KnowledgeChunker(Options.Create(rag)).Chunk(
            new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = "table", TableRowsPerChunk = 1 });

        var tableChunks = chunks.Where(chunk => chunk.PrefixText.Contains(header)).ToArray();
        Assert.Equal(2, tableChunks.Length);
        Assert.All(tableChunks, chunk =>
        {
            Assert.StartsWith(body, chunk.PrefixText);
            Assert.Contains(header, chunk.PrefixText);
        });
    }

    [Fact]
    public void 图片页无视觉描述时应携带相邻正文且保持零长坐标()
    {
        var body = "下图展示系统总体架构";
        var text = $"{body}\n";
        var sections = new List<DocumentSection>
        {
            new(body, Page: 1),
            new(string.Empty, Kind: DocumentSectionKind.Figure, Page: 1, RegionLabel: "image")
        };
        // 目标刻意小于全文，避免「全文不超过一个目标块」先短路绕过演示分块。
        var rag = new AiRagOptions { ChunkTargetChars = 5, ChunkOverlapChars = 0, ImageContextSize = 20 };

        var chunks = new KnowledgeChunker(Options.Create(rag))
            .Chunk(new ChunkRequest(sections, text), new ChunkPolicy { Preset = "picture" });

        var anchor = Assert.Single(chunks, chunk => chunk.StartPosition == chunk.EndPosition);
        Assert.Equal(body, anchor.Text);
        Assert.Equal(body, anchor.PrefixText);
    }

    [Fact]
    public void 已有视觉描述的图片区域不应再叠加上下文块()
    {
        var body = "下图展示系统总体架构";
        var text = $"{body}\n";
        var sections = new List<DocumentSection>
        {
            new(body, Page: 1),
            new(string.Empty, Kind: DocumentSectionKind.Figure, Page: 1, RegionLabel: "image",
                SemanticDescription: "系统架构图")
        };
        var rag = new AiRagOptions { ChunkTargetChars = 5, ChunkOverlapChars = 0, ImageContextSize = 20 };

        var chunks = new KnowledgeChunker(Options.Create(rag))
            .Chunk(new ChunkRequest(sections, text), new ChunkPolicy { Preset = "picture" });

        var anchors = chunks.Where(chunk => chunk.StartPosition == chunk.EndPosition).ToArray();
        var anchor = Assert.Single(anchors);
        Assert.False(string.IsNullOrWhiteSpace(anchor.Keywords));
    }

    [Fact]
    public void 新增预设应解析到预期策略且句向量需求随预设变化()
    {
        var chunker = new KnowledgeChunker(Options.Create(new AiRagOptions()));

        Assert.True(chunker.RequiresSentenceEmbeddings("summary"));
        Assert.True(chunker.RequiresSentenceEmbeddings("enriched"));
        Assert.False(chunker.RequiresSentenceEmbeddings("outline"));
        Assert.False(chunker.RequiresSentenceEmbeddings("email"));
        Assert.False(chunker.RequiresSentenceEmbeddings((string?)null));
    }

    [Fact]
    public void 大纲预设应按标题层级组织分段()
    {
        var sections = new List<DocumentSection>
        {
            new("第一章" + new string('甲', 80), Heading: "第一章", HeadingLevel: 1, Page: 1)
        };
        var text = string.Join("\n", sections.Select(section => section.Text));

        var chunks = new KnowledgeChunker(Options.Create(new AiRagOptions
            { ChunkTargetChars = 40, ChunkOverlapChars = 0 }))
            .Chunk(new ChunkRequest(sections, text), new ChunkPolicy { Preset = "outline" });

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk => Assert.Equal("第一章", chunk.Heading));
    }

    [Fact]
    public void manual预设缺少人工边界应显式拒绝()
    {
        var chunker = new KnowledgeChunker(Options.Create(new AiRagOptions()));

        // manual 不再是「永远不可用」的占位：未提交人工边界时必须拒绝，避免静默按递归策略误切。
        var exception = Assert.Throws<DomainException>(() =>
            chunker.Chunk(new ChunkRequest([], "需要切块的正文" + new string('甲', 50)),
                new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Manual }));

        Assert.Contains("manual 预设必须提交人工切块边界", exception.Message);
    }

    [Fact]
    public void dsl预设未绑定管线应显式拒绝()
    {
        var chunker = new KnowledgeChunker(Options.Create(new AiRagOptions()));

        var exception = Assert.Throws<DomainException>(() =>
            chunker.Chunk(new ChunkRequest([], "需要切块的正文" + new string('甲', 50)),
                new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Dsl }));

        Assert.Contains("切块管线", exception.Message);
    }

    [Fact]
    public void manual预设应按人工边界物化并补齐空白区间()
    {
        var chunker = new KnowledgeChunker(Options.Create(new AiRagOptions()));
        var text = "开头片段" + new string('甲', 60) + "人工段落";

        const int manualStart = 4 + 60;
        var chunks = chunker.Chunk(new ChunkRequest([], text),
            new ChunkPolicy
            {
                Preset = AiKnowledgeChunkingPresets.Manual,
                ManualBoundaries =
                [
                    new AiKnowledgeManualChunkBoundary(manualStart, manualStart + "人工段落".Length)
                ]
            });

        Assert.Equal(2, chunks.Count);
        Assert.Equal("auto", chunks[0].SourceKind);
        Assert.Equal("manual", chunks[1].SourceKind);
        Assert.Equal("人工段落", chunks[1].Text);
    }

    [Fact]
    public void 预设枚举应覆盖新增的七个取值()
    {
        // 原有 6 个 + 新增 7 个（manual/dsl 为占位，保存但不可切块），合计 13 个常量；
        // PRD 文案写“扩到 12 种”与清单不一致，以显式枚举清单为准并在此锁定。
        var added = new[]
        {
            AiKnowledgeChunkingPresets.Outline, AiKnowledgeChunkingPresets.Summary,
            AiKnowledgeChunkingPresets.Enriched, AiKnowledgeChunkingPresets.Picture,
            AiKnowledgeChunkingPresets.Email, AiKnowledgeChunkingPresets.Manual,
            AiKnowledgeChunkingPresets.Dsl
        };

        Assert.Equal(7, added.Length);
        Assert.All(added, name => Assert.True(AiKnowledgeChunkingPresets.IsKnown(name)));
        Assert.False(AiKnowledgeChunkingPresets.IsKnown("unknown"));
    }
}
