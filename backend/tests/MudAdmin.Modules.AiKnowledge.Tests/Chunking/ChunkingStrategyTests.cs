using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

public sealed class ChunkingStrategyTests
{
    private static readonly ChunkingOptions CharOptions = new()
    {
        TargetChars = 100,
        OverlapChars = 0
    };

    [Fact]
    public void 递归分块无分隔符时应硬切且位置连续覆盖全文()
    {
        var text = new string('a', 250);
        var options = CharOptions with { TargetChars = 100, OverlapChars = 0 };

        var chunks = new RecursiveChunkingStrategy().Chunk(text, options);

        Assert.Equal(3, chunks.Count);
        Assert.Equal(0, chunks[0].StartPosition);
        Assert.Equal(text.Length, chunks[^1].EndPosition);
        Assert.Equal(string.Concat(chunks.Select(c => c.Text)), text);
        for (var i = 1; i < chunks.Count; i++)
        {
            Assert.Equal(chunks[i - 1].EndPosition, chunks[i].StartPosition);
        }
    }

    [Fact]
    public void 递归分块应在中文句号边界处断开而不拦腰切句()
    {
        // 每个句子固定 2 字符 + 句号；目标 8 字符：只应整句打包，不切碎句子。
        var text = "甲乙。丙丁。戊己。庚辛。壬癸。子丑。寅卯。辰巳。";
        var options = new ChunkingOptions { TargetChars = 8, OverlapChars = 0 };

        var chunks = new RecursiveChunkingStrategy().Chunk(text, options);

        Assert.NotEmpty(chunks);
        foreach (var chunk in chunks)
        {
            foreach (var sentence in chunk.Text.Split('。', StringSplitOptions.RemoveEmptyEntries))
            {
                Assert.Equal(2, sentence.Length);
            }
        }
    }

    [Fact]
    public void 递归分块硬切时不应产生孤立代理对()
    {
        var text = string.Concat(Enumerable.Repeat("\U0001F600", 8)); // 4 个 emoji，每个占 2 code unit
        var options = new ChunkingOptions { TargetChars = 3, OverlapChars = 0 };

        var chunks = new RecursiveChunkingStrategy().Chunk(text, options);

        Assert.NotEmpty(chunks);
        foreach (var chunk in chunks)
        {
            Assert.True(AllSurrogatesPaired(chunk.Text), "分块切碎了代理对");
        }
        Assert.Equal(text, string.Concat(chunks.Select(c => c.Text)));
    }

    [Fact]
    public void 空白文档应由分块门面拒绝()
    {
        var chunker = new KnowledgeChunker(
            Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions()));

        Assert.Throws<DomainException>(() => chunker.Chunk("  \r\n "));
    }

    [Fact]
    public void Token感知分块应按token上限切块并覆盖全文()
    {
        var tokenizerAvailable = TokenCounter.TryGetTokenOffsets("gpt-4", "知识") is not null;
        var text = string.Concat(Enumerable.Repeat("知识库检索增强。", 200));
        var options = new ChunkingOptions
        {
            TargetTokens = 80,
            OverlapTokens = 10,
            TokenizerModel = "gpt-4"
        };

        var chunks = new TokenAwareChunkingStrategy().Chunk(text, options);

        Assert.NotEmpty(chunks);
        Assert.Equal(0, chunks[0].StartPosition);
        Assert.Equal(text.Length, chunks[^1].EndPosition);
        foreach (var chunk in chunks)
        {
            Assert.False(string.IsNullOrWhiteSpace(chunk.Text));
            Assert.True(chunk.EndPosition > chunk.StartPosition);
            if (tokenizerAvailable)
            {
                Assert.True(TokenCounter.Count("gpt-4", chunk.Text) <= options.TargetTokens,
                    "分块 token 数超过窗口上限");
            }
        }
    }

    [Fact]
    public void 分块门面应按配置选择策略()
    {
        var rag = Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions
        {
            ChunkingStrategy = MudAdmin.SharedKernel.Options.AiRagOptions.ChunkingStrategyTokenAware,
            ChunkTargetTokens = 50
        });
        var chunker = new KnowledgeChunker(rag);

        var chunks = chunker.Chunk(string.Concat(Enumerable.Repeat("测试内容。", 100)));

        Assert.NotEmpty(chunks);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("paper")]
    [InlineData("laws")]
    public void 全文不超过目标块时应整篇成块且不依赖预设(string? preset)
    {
        var rag = Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions
        {
            ChunkTargetChars = 500,
            ChunkOverlapChars = 80
        });
        var chunker = new KnowledgeChunker(rag);
        var text = "第一段正文。\n\n第二段正文。";

        var chunks = chunker.Chunk(new ChunkRequest([], text), new ChunkPolicy { Preset = preset });

        var chunk = Assert.Single(chunks);
        Assert.Equal(text, chunk.Text);
        Assert.Equal(0, chunk.StartPosition);
        Assert.Equal(text.Length, chunk.EndPosition);
    }

    [Fact]
    public void 短文档整篇成块时不物化隐藏父行()
    {
        var rag = Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions
        {
            ParentChildEnabled = true,
            ChunkTargetChars = 500,
            ParentChunkTargetChars = 1500
        });
        var chunker = new KnowledgeChunker(rag);
        var text = "第一段正文。\n\n第二段正文。";

        var chunk = Assert.Single(chunker.Chunk(new ChunkRequest([], text)));

        Assert.True(chunk.IsVisible);
        Assert.Null(chunk.ParentKey);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(50, true)]
    public void 重叠百分比应同时作用于Token模式(int percent, bool expectOverlap)
    {
        var rag = Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions
        {
            ChunkingStrategy = MudAdmin.SharedKernel.Options.AiRagOptions.ChunkingStrategyTokenAware,
            ChunkTargetChars = 100,
            ChunkOverlapChars = 0,
            ChunkTargetTokens = 20,
            ChunkOverlapTokens = 0
        });
        var chunker = new KnowledgeChunker(rag);
        var text = string.Concat(Enumerable.Repeat("知识库检索增强。", 60));

        var chunks = chunker.Chunk(new ChunkRequest([], text), new ChunkPolicy { OverlapPercent = percent });

        Assert.True(chunks.Count > 1);
        if (expectOverlap)
        {
            Assert.True(chunks[1].StartPosition < chunks[0].EndPosition, "百分比未生效到 token 重叠");
        }
        else
        {
            Assert.Equal(chunks[0].EndPosition, chunks[1].StartPosition);
        }
    }

    [Theory]
    [InlineData("abcd中文", 3)]
    [InlineData("ab", 1)]
    [InlineData("中文", 2)]
    public void 启发式token估算应保持英文四字符中文单字符(string text, int expected)
    {
        Assert.Equal(expected, TokenCounter.Heuristic(text));
    }

    [Fact]
    public void 标题树分块应带祖先面包屑且位置为全文坐标()
    {
        var sections = new List<DocumentSection>
        {
            new("第一章\n引言正文", Heading: "第一章", HeadingLevel: 1),
            new("1.1 背景\n背景正文", Heading: "1.1 背景", HeadingLevel: 2)
        };
        var fullText = string.Join("\n", sections.Select(section => section.Text));
        var options = new ChunkingOptions { TargetChars = 200, OverlapChars = 0 };

        var chunks = new HierarchicalMergerChunkingStrategy().ChunkSections(sections, fullText, options);

        Assert.Contains(chunks, chunk => chunk.Text.Contains("第一章 > 1.1 背景", StringComparison.Ordinal));
        Assert.All(chunks, chunk => Assert.True(chunk.EndPosition > chunk.StartPosition));
        Assert.Equal("第一章", chunks[0].Heading);
        Assert.Equal(fullText.Length, chunks[^1].EndPosition);
        // 面包屑只进 PrefixText，坐标区间仍指向正文
        Assert.Contains(chunks, chunk => chunk.PrefixText.Contains("第一章 > 1.1 背景", StringComparison.Ordinal));
    }

    [Fact]
    public void 父子分块应物化隐藏父行且子块共享父块键()
    {
        var rag = Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions
        {
            ParentChildEnabled = true,
            ChunkTargetChars = 100,
            ChunkOverlapChars = 0,
            ParentChunkTargetChars = 300
        });
        var chunker = new KnowledgeChunker(rag);
        var text = new string('文', 900);

        var chunks = chunker.Chunk(new ChunkRequest([], text, KnowledgeId: 1, DocumentId: 2));

        var hidden = chunks.Where(chunk => !chunk.IsVisible).ToArray();
        var visible = chunks.Where(chunk => chunk.IsVisible).ToArray();
        Assert.NotEmpty(hidden);
        Assert.NotEmpty(visible);
        Assert.All(hidden, chunk =>
        {
            Assert.True(chunk.Text.Length <= 300);
            Assert.False(string.IsNullOrEmpty(chunk.ParentKey));
        });
        Assert.All(visible, chunk => Assert.False(string.IsNullOrEmpty(chunk.ParentKey)));
        var visibleKeys = visible.Select(chunk => chunk.ParentKey).ToHashSet();
        Assert.All(hidden, chunk => Assert.Contains(chunk.ParentKey, visibleKeys));
        Assert.Contains(visible, chunk => chunk.Text.Length <= 100);
        Assert.Equal(0, chunks[0].StartPosition);
        Assert.False(chunks[0].IsVisible);
        Assert.Equal(text.Length, chunks[^1].EndPosition);
    }

    [Fact]
    public void 语义分块超长单句应按目标字符上限硬切且位置连续()
    {
        var text = new string('文', 250);

        var sentences = SemanticChunker.SplitSentences(text, 100);

        Assert.Equal(3, sentences.Count);
        Assert.Equal(text, string.Concat(sentences.Select(sentence => sentence.Text)));
        Assert.Equal(0, sentences[0].Start);
        Assert.Equal(100, sentences[1].Start);
        Assert.Equal(text.Length, sentences[^1].End);
    }

    [Fact]
    public void 语义分块句子拆分应覆盖原文且位置精确()
    {
        var text = "第一句。第二句！第三句？";

        var sentences = SemanticChunker.SplitSentences(text);

        Assert.Equal(3, sentences.Count);
        Assert.Equal(text, string.Concat(sentences.Select(sentence => sentence.Text)));
        Assert.Equal(0, sentences[0].Start);
        Assert.Equal(text.Length, sentences[^1].End);
    }

    [Fact]
    public void 语义分块应在相似度低谷处断开()
    {
        var sourceText = "A。B。C。";
        var sentences = new List<SentenceSpan>
        {
            new("A。", 0, 2),
            new("B。", 2, 4),
            new("C。", 4, 6)
        };
        // A≈B（高相似），B≈C（低相似）→ 应在 B 与 C 之间断开。
        var embeddings = new ReadOnlyMemory<float>[]
        {
            new float[] { 1f, 0f },
            new float[] { 0.99f, 0.14f },
            new float[] { 0f, 1f }
        };

        var chunks = SemanticChunker.Group(sourceText, sentences, embeddings, 1000, 0.5);

        Assert.Equal(2, chunks.Count);
        Assert.Equal("A。B。", chunks[0].Text);
        Assert.Equal("C。", chunks[1].Text);
        Assert.Equal(0, chunks[0].StartPosition);
        Assert.Equal(4, chunks[1].StartPosition);
        Assert.Equal(sourceText.Length, chunks[^1].EndPosition);
    }

    [Fact]
    public void 未知分块策略应直接拒绝而不是静默回退()
    {
        Assert.Throws<DomainException>(() => KnowledgeChunkingStrategies.Resolve("Unknown"));
        Assert.Throws<DomainException>(() => KnowledgeChunkingStrategies.Resolve(null));
        Assert.Throws<DomainException>(() => KnowledgeChunkingStrategies.Resolve(""));
        Assert.False(KnowledgeChunkingStrategies.IsKnown("Unknown"));
        Assert.True(KnowledgeChunkingStrategies.IsKnown("semantic"));
    }

    [Fact]
    public void 语义策略缺少句向量时应退化并保持坐标契约()
    {
        var rag = Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions
        {
            ChunkingStrategy = MudAdmin.SharedKernel.Options.AiRagOptions.ChunkingStrategySemantic,
            ChunkTargetChars = 40,
            ChunkOverlapChars = 0
        });
        var chunker = new KnowledgeChunker(rag);
        var text = string.Concat(Enumerable.Repeat("语义分块退化用例。", 20));

        Assert.True(chunker.RequiresSentenceEmbeddings("semantic"));
        var chunks = chunker.Chunk(new ChunkRequest([], text));

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk =>
        {
            Assert.Equal(string.Empty, chunk.PrefixText);
            Assert.Equal(text[chunk.StartPosition..chunk.EndPosition], chunk.Text);
        });
    }

    [Fact]
    public void 语义预设缺句向量应记录切块降级注记()
    {
        var rag = Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions
        {
            ChunkTargetChars = 40,
            ChunkOverlapChars = 0
        });
        var chunker = new KnowledgeChunker(rag);
        var text = string.Concat(Enumerable.Repeat("切块降级可见性用例。", 20));
        var notes = new List<string>();
        using var recorder = new AiKnowledgeMetricsRecorder();

        chunker.Chunk(new ChunkRequest([], text),
            new ChunkPolicy { Preset = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledgeChunkingPresets.Summary },
            notes);

        Assert.Contains(notes, note => note.StartsWith("chunking_fallback=recursive_reason",
            StringComparison.Ordinal));
        Assert.Contains(recorder.Counters,
            sample => sample.Instrument == "indexing.chunking.fallback.count"
                      && sample.Tags == "reason=recursive_reason" && sample.Value == 1);
    }

    [Fact]
    public void 父子分块子块应继承章节标题与页码()
    {
        var rag = Microsoft.Extensions.Options.Options.Create(new MudAdmin.SharedKernel.Options.AiRagOptions
        {
            ParentChildEnabled = true,
            ChunkTargetChars = 40,
            ChunkOverlapChars = 0,
            ParentChunkTargetChars = 120
        });
        var chunker = new KnowledgeChunker(rag);
        var sections = new List<DocumentSection>
        {
            new("第一章\n" + new string('甲', 200), Heading: "第一章", HeadingLevel: 1, Page: 3)
        };
        var text = string.Join("\n", sections.Select(section => section.Text));

        var chunks = chunker.Chunk(new ChunkRequest(sections, text));

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk =>
        {
            Assert.Equal("第一章", chunk.Heading);
            Assert.Equal(3, chunk.Page);
        });
        Assert.All(chunks.Where(chunk => chunk.IsVisible),
            chunk => Assert.False(string.IsNullOrEmpty(chunk.ParentKey)));
    }

    private static bool AllSurrogatesPaired(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                {
                    return false;
                }
                i++;
            }
            else if (char.IsLowSurrogate(text[i]))
            {
                return false;
            }
        }
        return true;
    }
}
