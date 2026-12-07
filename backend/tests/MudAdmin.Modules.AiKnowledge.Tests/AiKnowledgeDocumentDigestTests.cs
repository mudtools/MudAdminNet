using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Tests;

public sealed class AiKnowledgeDocumentDigestTests
{
    [Fact]
    public void 完成索引写入digest且重处理保留以便复用()
    {
        var now = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var document = AiKnowledgeDocument.Create(10, 1, "a.txt", "text/plain", 10, 7);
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
}
