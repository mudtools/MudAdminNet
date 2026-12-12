using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Tests.Domain;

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

        document.Reprocess(now, AiKnowledgeOcrMode.Default);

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

        document.Reprocess(now, AiKnowledgeOcrMode.Default);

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
        document.Reprocess(now, AiKnowledgeOcrMode.Default);

        document.Claim(2, now.AddMinutes(5));
        document.Complete(document.IndexGeneration, 100, 3, now, null, null, "digest-2");

        Assert.Null(document.EnhanceNote);
    }

    [Fact]
    public void 解析档位应随完成结果落库且重处理切换档位清空诊断()
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var document = AiKnowledgeDocument.Create(10, 1, "scan.pdf", "application/pdf", 10, 7,
            $"T{Guid.NewGuid():N}");

        document.Reprocess(now, AiKnowledgeOcrMode.Enhanced);
        Assert.Equal(AiKnowledgeOcrMode.Enhanced, document.OcrMode);
        document.Claim(1, now.AddMinutes(5));
        document.Complete(document.IndexGeneration, 99, 3, now,
            diagnostics: AiKnowledgeExtractionDiagnostics.FromPages([2, 5], [3]));

        Assert.Equal(AiKnowledgeOcrMode.Enhanced, document.OcrMode);
        Assert.True(document.OcrApplied);
        Assert.Equal("2,5", document.OcrPages);
        Assert.Equal("3", document.UnreadablePages);

        // 切回基础档位的重处理应清空上一代 OCR 诊断
        document.Reprocess(now, AiKnowledgeOcrMode.Basic);
        Assert.Equal(AiKnowledgeOcrMode.Basic, document.OcrMode);
        Assert.False(document.OcrApplied);
        Assert.Null(document.OcrPages);
        Assert.Null(document.UnreadablePages);
    }

    [Fact]
    public void 未知解析档位应被拒绝()
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var document = AiKnowledgeDocument.Create(10, 1, "scan.pdf", "application/pdf", 10, 7,
            $"T{Guid.NewGuid():N}");

        Assert.Throws<MudAdmin.SharedKernel.Exceptions.DomainException>(() => document.Reprocess(now, "Thorough"));
        Assert.Throws<MudAdmin.SharedKernel.Exceptions.DomainException>(() =>
            AiKnowledgeDocument.Create(10, 1, "scan.pdf", "application/pdf", 10, 7, $"T{Guid.NewGuid():N}",
                ocrMode: "Thorough"));
    }

    [Fact]
    public void 视觉档位应被接受并保留到文档()
    {
        var vision = AiKnowledgeDocument.Create(10, 1, "scan.pdf", "application/pdf", 10, 7,
            $"T{Guid.NewGuid():N}", ocrMode: AiKnowledgeOcrMode.Vision);

        Assert.Equal(AiKnowledgeOcrMode.Vision, vision.OcrMode);
    }
}
