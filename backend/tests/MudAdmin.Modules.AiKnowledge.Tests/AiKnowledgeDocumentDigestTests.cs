using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Tests;

public sealed class AiKnowledgeDocumentDigestTests
{
    [Fact]
    public void 完成索引写入digest且重处理保留以便复用()
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var document = AiKnowledgeDocument.Create(10, 1, "a.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Claim(1, now.AddMinutes(5));

        document.Complete(document.IndexGeneration, 99, 3, now, "注记", """{"level":"公开"}""", "digest-1");

        Assert.Equal("digest-1", document.IndexDigest);
        Assert.Equal("""{"level":"公开"}""", document.MetaFieldsJson);

        document.Reprocess(now);

        // digest 与元数据保留到下一次索引：命中时直接复用上一代分段；未命中则在完成时覆盖。
        Assert.Equal("digest-1", document.IndexDigest);
        Assert.Equal("""{"level":"公开"}""", document.MetaFieldsJson);
        Assert.Equal(AiKnowledgeDocumentStatus.Pending, document.Status);
    }

    [Fact]
    public void 重处理应保留增强注记以便digest命中时复用()
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var document = AiKnowledgeDocument.Create(10, 1, "a.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Claim(1, now.AddMinutes(5));
        document.Complete(document.IndexGeneration, 99, 3, now, "部分分块增强失败（1/3）", null, "digest-1");

        document.Reprocess(now);

        // digest 命中时关键词/问题字段随分段一并复用，注记仍是这批字段的准确描述，不能在重处理时清空。
        Assert.Equal("部分分块增强失败（1/3）", document.EnhanceNote);
    }

    [Fact]
    public void 完整重索引应覆盖上一代增强注记()
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var document = AiKnowledgeDocument.Create(10, 1, "a.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Claim(1, now.AddMinutes(5));
        document.Complete(document.IndexGeneration, 99, 3, now, "部分分块增强失败（1/3）", null, "digest-1");
        document.Reprocess(now);

        document.Claim(2, now.AddMinutes(5));
        document.Complete(document.IndexGeneration, 100, 3, now, null, null, "digest-2");

        Assert.Null(document.EnhanceNote);
    }

    [Fact]
    public void 增强识别模式应随完成结果落库且普通重处理恢复标准()
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var document = AiKnowledgeDocument.Create(10, 1, "scan.pdf", "application/pdf", 10, 7,
            $"T{Guid.NewGuid():N}");

        document.Reprocess(now, enhancedOcr: true);
        Assert.Equal(AiKnowledgeOcrMode.Thorough, document.OcrMode);
        document.Claim(1, now.AddMinutes(5));
        document.Complete(document.IndexGeneration, 99, 3, now,
            diagnostics: AiKnowledgeExtractionDiagnostics.FromPages([2, 5], [3]));

        Assert.Equal(AiKnowledgeOcrMode.Thorough, document.OcrMode);
        Assert.True(document.OcrApplied);
        Assert.Equal("2,5", document.OcrPages);
        Assert.Equal("3", document.UnreadablePages);

        // 普通重索引 = 显式改回标准模式，并清空上一代 OCR 诊断
        document.Reprocess(now);
        Assert.Equal(AiKnowledgeOcrMode.Standard, document.OcrMode);
        Assert.False(document.OcrApplied);
        Assert.Null(document.OcrPages);
        Assert.Null(document.UnreadablePages);
    }
}
