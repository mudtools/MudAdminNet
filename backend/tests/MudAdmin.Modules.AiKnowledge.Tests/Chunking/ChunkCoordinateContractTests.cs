using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using Microsoft.Extensions.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// 块坐标契约：四种策略 × 多类语料，逐块校验四条不变量。
/// <list type="number">
/// <item><c>0 &lt;= Start &lt; End &lt;= fullText.Length</c></item>
/// <item><c>Text == PrefixText + fullText[Start..End]</c></item>
/// <item>块按文档顺序排列（起始偏移不回退）</item>
/// <item><c>ChunkIndex</c> 从 0 连续递增</item>
/// </list>
/// </summary>
public sealed class ChunkCoordinateContractTests
{
    private static readonly string[] StrategyNames =
    [
        AiRagOptions.ChunkingStrategyRecursive,
        AiRagOptions.ChunkingStrategyTokenAware,
        AiRagOptions.ChunkingStrategyHierarchical,
        AiRagOptions.ChunkingStrategySemantic
    ];

    public static TheoryData<string, string> Corpora()
    {
        var data = new TheoryData<string, string>();
        foreach (var strategy in StrategyNames)
        {
            data.Add(strategy, "多段落文本。\n\n第二段包含重复句子。重复句子。\n\n第三段。");
            data.Add(strategy, "第一章\n引言正文\n1.1 背景\n背景正文\n1.2 目标\n目标正文");
            data.Add(strategy, string.Concat(Enumerable.Repeat("\U0001F600中", 40)));
            data.Add(strategy, new string('无', 800));
            data.Add(strategy, "重复段落。\n\n重复段落。\n\n重复段落。");
            data.Add(strategy, "第一行\r\n第二行\r\n\r\n第三行\r\n");
            // 表格感知切片：整段表格按行打包并重复表头；以及“表格 + 后续段落”的混合区间。
            data.Add(strategy, BuildMarkdownTable(30));
            data.Add(strategy, BuildMarkdownTable(4) + "\n\n表格后的说明段落，用于验证非表格内容不被吞掉。");
        }

        return data;
    }

    private static string BuildMarkdownTable(int rows)
    {
        var lines = new List<string> { "| 编号 | 名称 | 数量 |", "| --- | --- | --- |" };
        for (var index = 1; index <= rows; index++)
        {
            lines.Add($"| {index} | 项目{index} | {index * 7} |");
        }

        return string.Join("\n", lines) + "\n";
    }

    [Theory]
    [MemberData(nameof(Corpora))]
    public void 各策略产出均应满足块坐标契约(string strategyName, string text)
    {
        var chunker = CreateChunker(strategyName, parentChild: false);

        var chunks = chunker.Chunk(new ChunkRequest([], text));

        AssertInvariants(text, chunks);
    }

    [Theory]
    [MemberData(nameof(Corpora))]
    public void 父子模式下各策略产出仍应满足块坐标契约(string strategyName, string text)
    {
        var chunker = CreateChunker(strategyName, parentChild: true);

        var chunks = chunker.Chunk(new ChunkRequest([], text));

        AssertInvariants(text, chunks);
        // 短文档整篇成块时不再物化父行；其余情况父行隐藏并与子块共享 ParentKey。
        if (chunks.Count == 1)
        {
            Assert.True(chunks[0].IsVisible);
            Assert.Null(chunks[0].ParentKey);
        }
        else
        {
            Assert.Contains(chunks, chunk => !chunk.IsVisible);
            Assert.All(chunks.Where(chunk => !chunk.IsVisible),
                chunk =>
                {
                    Assert.Equal(ChunkContentKind.HiddenParent, chunk.ContentKind);
                    Assert.Equal(string.Empty, chunk.PrefixText);
                });
            // 父行区间必须恰好等于其可见子块并集边界。
            var parents = chunks.Where(chunk => !chunk.IsVisible).ToArray();
            Assert.All(parents, parent =>
            {
                var children = chunks.Where(chunk => chunk.IsVisible && chunk.ParentKey == parent.ParentKey);
                Assert.Equal(children.Min(chunk => chunk.StartPosition), parent.StartPosition);
                Assert.Equal(children.Max(chunk => chunk.EndPosition), parent.EndPosition);
            });
        }
    }

    [Fact]
    public void 结构化片段与全文同源时父子分块应满足坐标契约()
    {
        var sections = new List<DocumentSection>
        {
            new("第一章\n" + new string('甲', 300), Heading: "第一章", HeadingLevel: 1, Page: 1),
            new("第二章\n" + new string('乙', 300), Heading: "第二章", HeadingLevel: 1, Page: 2)
        };
        var text = string.Join("\n", sections.Select(section => section.Text));
        var chunker = CreateChunker(AiRagOptions.ChunkingStrategyRecursive, parentChild: true);

        var chunks = chunker.Chunk(new ChunkRequest(sections, text));

        AssertInvariants(text, chunks);
        Assert.Contains(chunks, chunk => chunk.Heading == "第一章" && chunk.Page == 1);
        Assert.Contains(chunks, chunk => chunk.Heading == "第二章" && chunk.Page == 2);
    }

    [Fact]
    public void 块起点与片段起点重合时应回填页内坐标()
    {
        var sections = new List<DocumentSection>
        {
            new("第一段起始。" + new string('甲', 120), Page: 3, Top: 111.5, Left: 61.25),
            new("第二段起始。" + new string('乙', 120), Page: 4, Top: 222.5, Left: 88.75)
        };
        var text = string.Join("\n", sections.Select(section => section.Text));
        var chunker = CreateChunker(AiRagOptions.ChunkingStrategyRecursive, parentChild: false);

        var chunks = chunker.Chunk(new ChunkRequest(sections, text));

        // 首个片段起点（全文 0）必被某块命中，坐标原样落块
        var first = chunks.First(chunk => chunk.StartPosition == 0);
        Assert.Equal(111.5, first.Top);
        Assert.Equal(61.25, first.Left);
        // 任何带坐标的块必须恰好从某个结构化片段起点出发
        var starts = new HashSet<int> { 0, sections[0].Text.Length + 1 };
        Assert.All(chunks.Where(chunk => chunk.Top is not null || chunk.Left is not null),
            chunk => Assert.Contains(chunk.StartPosition, starts));
    }

    [Fact]
    public void 无结构化片段时块页内坐标应为空()
    {
        var text = string.Concat(Enumerable.Repeat("无片段正文。", 20));
        var chunker = CreateChunker(AiRagOptions.ChunkingStrategyRecursive, parentChild: false);

        var chunks = chunker.Chunk(new ChunkRequest([], text));

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk =>
        {
            Assert.Null(chunk.Top);
            Assert.Null(chunk.Left);
        });
    }

    [Fact]
    public void 占位块允许零长区间且正文等于前缀()
    {
        var text = "前文正文";
        var chunks = new List<TextChunk>
        {
            new()
            {
                Text = "前文正文", PrefixText = "前文正文", ChunkIndex = 0,
                StartPosition = 0, EndPosition = 0, ContentKind = ChunkContentKind.Placeholder
            }
        };

        ChunkCoordinateContract.Verify(text, chunks);
    }

    [Fact]
    public void 非占位块出现零长正文区间应抛出领域异常()
    {
        var text = "前文正文";
        var chunks = new List<TextChunk>
        {
            new() { Text = "前文正文", PrefixText = "", ChunkIndex = 0, StartPosition = 0, EndPosition = 0 }
        };

        var exception = Assert.Throws<DomainException>(() => ChunkCoordinateContract.Verify(text, chunks));

        Assert.Contains("仅占位块允许零长", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 占位块正文超出前缀应抛出领域异常()
    {
        var text = "前文正文";
        var chunks = new List<TextChunk>
        {
            new()
            {
                Text = "凭空多出的正文", PrefixText = "前文正文", ChunkIndex = 0,
                StartPosition = 0, EndPosition = 0, ContentKind = ChunkContentKind.Placeholder
            }
        };

        var exception = Assert.Throws<DomainException>(() => ChunkCoordinateContract.Verify(text, chunks));

        Assert.Contains("零长占位块", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 坐标被破坏时应抛出领域异常()
    {
        var text = "第一段正文。";
        var broken = new List<TextChunk>
        {
            new() { Text = "第一段正文。", PrefixText = "", ChunkIndex = 0, StartPosition = 0, EndPosition = text.Length },
            new() { Text = "越界", PrefixText = "", ChunkIndex = 1, StartPosition = text.Length - 1, EndPosition = text.Length + 5 }
        };

        var exception = Assert.Throws<DomainException>(() => ChunkCoordinateContract.Verify(text, broken));

        Assert.Contains("坐标区间", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 正文与坐标区间不一致时应抛出领域异常()
    {
        var text = "第一段正文。";
        var broken = new List<TextChunk>
        {
            new() { Text = "篡改后的正文", PrefixText = "", ChunkIndex = 0, StartPosition = 0, EndPosition = text.Length }
        };

        var exception = Assert.Throws<DomainException>(() => ChunkCoordinateContract.Verify(text, broken));

        Assert.Contains("坐标契约", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 块顺序回退时应抛出领域异常()
    {
        var text = "甲乙丙丁戊己庚辛";
        var broken = new List<TextChunk>
        {
            new() { Text = "戊己庚辛", PrefixText = "", ChunkIndex = 0, StartPosition = 4, EndPosition = 8 },
            new() { Text = "甲乙丙丁", PrefixText = "", ChunkIndex = 1, StartPosition = 0, EndPosition = 4 }
        };

        var exception = Assert.Throws<DomainException>(() => ChunkCoordinateContract.Verify(text, broken));

        Assert.Contains("回退", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 子块超出隐藏父行区间时应抛出领域异常()
    {
        const string text = "甲乙丙丁戊己庚辛";
        var parentKey = "parent-key";
        var broken = new List<TextChunk>
        {
            new()
            {
                Text = "甲乙丙丁", PrefixText = "", ChunkIndex = 0,
                StartPosition = 0, EndPosition = 4, ParentKey = parentKey,
                IsVisible = false, ContentKind = ChunkContentKind.HiddenParent
            },
            new()
            {
                Text = "戊己庚辛", PrefixText = "", ChunkIndex = 1,
                StartPosition = 4, EndPosition = 8, ParentKey = parentKey, IsVisible = true
            }
        };

        var exception = Assert.Throws<DomainException>(() => ChunkCoordinateContract.Verify(text, broken));

        Assert.Contains("未覆盖子块实际区间", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 父行区间包含子块并集即可满足契约()
    {
        const string text = "甲乙丙丁戊己庚辛";
        const string parentKey = "parent-key";
        // DSL 变换（filter/merge）丢弃边界子块后，父行保留原覆盖范围仍应视为安全：喂父块正文依旧包含命中子块原文。
        var chunks = new List<TextChunk>
        {
            new()
            {
                Text = "甲乙丙丁戊己庚辛", PrefixText = "", ChunkIndex = 0,
                StartPosition = 0, EndPosition = 8, ParentKey = parentKey,
                IsVisible = false, ContentKind = ChunkContentKind.HiddenParent
            },
            new()
            {
                Text = "乙丙", PrefixText = "", ChunkIndex = 1,
                StartPosition = 1, EndPosition = 3, ParentKey = parentKey, IsVisible = true
            },
            new()
            {
                Text = "戊己", PrefixText = "", ChunkIndex = 2,
                StartPosition = 4, EndPosition = 6, ParentKey = parentKey, IsVisible = true
            }
        };

        ChunkCoordinateContract.Verify(text, chunks);
    }

    private static KnowledgeChunker CreateChunker(string strategyName, bool parentChild)
        => new(Options.Create(new AiRagOptions
        {
            ChunkingStrategy = strategyName,
            ChunkTargetChars = 60,
            ChunkOverlapChars = 10,
            ChunkTargetTokens = 40,
            ChunkOverlapTokens = 5,
            ChunkTokenizerModel = "gpt-4",
            ParentChildEnabled = parentChild,
            ParentChunkTargetChars = 180,
            SemanticBreakpointPercentile = 0.25,
            SemanticCrossSectionBreak = true
        }));

    private static void AssertInvariants(string fullText, IReadOnlyList<TextChunk> chunks)
    {
        Assert.NotEmpty(chunks);
        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            Assert.Equal(index, chunk.ChunkIndex);
            Assert.InRange(chunk.StartPosition, 0, fullText.Length - 1);
            Assert.True(chunk.EndPosition > chunk.StartPosition, $"块 #{index} 区间为空");
            Assert.True(chunk.EndPosition <= fullText.Length, $"块 #{index} 越界");
            var body = fullText[chunk.StartPosition..chunk.EndPosition];
            var expected = chunk.PrefixText.Length == 0 ? body : chunk.PrefixText + body;
            Assert.Equal(expected, chunk.Text);
            if (index > 0)
            {
                Assert.True(chunk.StartPosition >= chunks[index - 1].StartPosition, $"块 #{index} 起始偏移回退");
            }
        }
    }
}
