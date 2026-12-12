using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Tests.Domain;

public sealed class AiKnowledgeMetadataSchemaTests
{
    [Fact]
    public void 解析应识别重要标签标记()
    {
        var fields = AiKnowledgeMetadataSchema.Parse(
            """[{"key":"dept","type":"string","important":true},{"key":"level"}]""");

        Assert.Equal(2, fields.Count);
        Assert.True(fields[0].Important);
        Assert.False(fields[1].Important);
    }

    [Fact]
    public void 规范化后未标记重要的字段不应写出多余属性()
    {
        var normalized = AiKnowledgeMetadataSchema.Normalize("""[{"key":"dept"},{"key":"level"}]""");

        Assert.NotNull(normalized);
        Assert.DoesNotContain("important", normalized, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 规范化应保留重要标签标记()
    {
        var normalized = AiKnowledgeMetadataSchema.Normalize("""[{"key":"dept","important":true}]""");

        Assert.NotNull(normalized);
        Assert.Contains("\"important\":true", normalized, StringComparison.Ordinal);
        var fields = AiKnowledgeMetadataSchema.Parse(normalized);
        Assert.True(Assert.Single(fields).Important);
    }
}
