using Microsoft.Extensions.Options;

using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

public sealed class QaChunkingTests
{
    [Fact]
    public void TAB形态应按问答行成块并写入真实问题()
    {
        var text = "如何退款\t联系在线客服\n如何开票\t在订单页申请";
        var chunker = CreateChunker();

        var chunks = chunker.Chunk(new ChunkRequest([], text, FileName: "faq.txt"),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Qa });

        Assert.Equal(2, chunks.Count);
        Assert.Equal("问题：如何退款\t回答：", chunks[0].PrefixText);
        Assert.Equal("问题：如何退款\t回答：联系在线客服", chunks[0].Text);
        Assert.Equal("如何退款", chunks[0].Questions);
        Assert.Equal("联系在线客服", text[chunks[0].StartPosition..chunks[0].EndPosition]);
        Assert.Equal("如何开票", chunks[1].Questions);
    }

    [Fact]
    public void CSV形态应按逗号首个分隔符拆分()
    {
        var text = "如何退款,联系客服\n如何开票,在订单页申请,附发票号";
        var chunker = CreateChunker();

        var chunks = chunker.Chunk(new ChunkRequest([], text, FileName: "faq.csv"),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Qa });

        Assert.Equal(2, chunks.Count);
        Assert.Equal("问题：如何退款\t回答：联系客服", chunks[0].Text);
        // 答案内的逗号保留在正文里
        Assert.Equal("在订单页申请,附发票号", chunks[1].Text["问题：如何开票\t回答：".Length..]);
    }

    [Fact]
    public void Markdown表格应跳过表头与分隔行()
    {
        var text = "| 问题 | 答案 |\n| --- | --- |\n| 如何退款 | 联系客服 |\n| 如何开票 | 在线申请 |";
        var result = QaChunkParser.Chunk(text);

        Assert.Equal(2, result.Chunks.Count);
        Assert.Equal("如何退款", result.Chunks[0].Questions);
        Assert.Equal("联系客服", text[result.Chunks[0].StartPosition..result.Chunks[0].EndPosition]);
        Assert.Equal("如何开票", result.Chunks[1].Questions);
        Assert.Equal(0, result.SkippedPairs);
    }

    [Fact]
    public void 无分隔符坏行应并入上一答案()
    {
        var text = "问一,答一第一行\n续行内容\n问二,答二";
        var result = QaChunkParser.Chunk(text);

        Assert.Equal(2, result.Chunks.Count);
        Assert.Equal(1, result.MergedLines);
        Assert.Equal("问题：问一\t回答：答一第一行\n续行内容", result.Chunks[0].Text);
        Assert.Equal(0, result.SkippedPairs);
    }

    [Fact]
    public void 空问答对应跳过并计数()
    {
        var text = ",\n问一,答一";
        var result = QaChunkParser.Chunk(text);

        var chunk = Assert.Single(result.Chunks);
        Assert.Equal(1, result.SkippedPairs);
        Assert.Equal("问一", chunk.Questions);
    }

    [Fact]
    public void 纯ASCII问答应使用英文模板()
    {
        var result = QaChunkParser.Chunk("how to refund,contact support");

        var chunk = Assert.Single(result.Chunks);
        Assert.Equal("Question: how to refund\tAnswer: ", chunk.PrefixText);
        Assert.Equal("contact support", chunk.Text[chunk.PrefixText.Length..]);
    }

    [Fact]
    public void 普通长文不因文件名走问答门控()
    {
        var chunker = CreateChunker();
        var text = string.Concat(Enumerable.Repeat("合同正文。", 30));

        var chunks = chunker.Chunk(new ChunkRequest([], text, FileName: "合同.pdf"),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Qa });

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk => Assert.DoesNotContain("问题：", chunk.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void docx或pdf抽取的问答文本应按内容形态成块()
    {
        var chunker = CreateChunker();
        var text = "如何退款\t联系在线客服\n如何开票\t在订单页申请";

        var chunks = chunker.Chunk(new ChunkRequest([], text, FileName: "faq.docx"),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Qa });

        Assert.Equal(2, chunks.Count);
        Assert.All(chunks, chunk => Assert.StartsWith("问题：", chunk.PrefixText, StringComparison.Ordinal));
    }

    [Fact]
    public void 问答门控只看内容形态且无问答形态时明确回落()
    {
        Assert.False(QaChunkParser.IsQaContent("全文没有任何分隔符也没有表格"));
        Assert.False(QaChunkParser.IsQaContent(string.Concat(Enumerable.Repeat("合同正文。", 30))));
        Assert.True(QaChunkParser.IsQaContent("如何退款,联系在线客服\n如何开票,在订单页申请"));

        var chunker = CreateChunker();
        var notes = new List<string>();
        var chunks = chunker.Chunk(
            new ChunkRequest([], "全文没有任何分隔符也没有表格", FileName: "faq.txt"),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Qa }, notes);

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk => Assert.DoesNotContain("问题：", chunk.Text, StringComparison.Ordinal));
        Assert.Contains(notes, note => note.StartsWith("qa_shape_fallback:", StringComparison.Ordinal));
    }

    private static KnowledgeChunker CreateChunker()
        => new(Options.Create(new AiRagOptions()));
}
