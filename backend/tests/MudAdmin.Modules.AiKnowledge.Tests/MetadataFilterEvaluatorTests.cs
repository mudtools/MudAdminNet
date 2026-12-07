using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests;

public sealed class MetadataFilterEvaluatorTests
{
    private static IReadOnlyList<AiKnowledgeDocumentMetaRow> Rows() =>
    [
        new(1, 10, """{"category":"制度","level":"公开","year":"2024","tags":["人事","考勤"]}"""),
        new(2, 10, """{"category":"制度","level":"内部","year":"2025","tags":["财务"]}"""),
        new(3, 10, """{"category":"报告","level":"公开","year":"2023","tags":[]}"""),
    ];

    [Fact]
    public void 与逻辑要求全部条件命中()
    {
        var filter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("category", AiMetadataOperators.Equal, "制度"),
            new AiMetadataFilterCondition("level", AiMetadataOperators.Equal, "公开"),
        ]);

        var result = MetadataFilterEvaluator.Evaluate(Rows(), filter);

        Assert.True(result.Applied);
        Assert.Equal([1L], result.DocumentIds);
    }

    [Fact]
    public void 或逻辑只要任一条件命中()
    {
        var filter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("level", AiMetadataOperators.Equal, "内部"),
            new AiMetadataFilterCondition("category", AiMetadataOperators.Equal, "报告"),
        ], "or");

        var result = MetadataFilterEvaluator.Evaluate(Rows(), filter);

        Assert.True(result.Applied);
        Assert.Equal([2L, 3L], result.DocumentIds.Order());
    }

    [Fact]
    public void 条件命中零文档时应用且返回空集()
    {
        var filter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("level", AiMetadataOperators.Equal, "机密"),
        ]);

        var result = MetadataFilterEvaluator.Evaluate(Rows(), filter);

        Assert.True(result.Applied);
        Assert.Empty(result.DocumentIds);
    }

    [Fact]
    public void 未声明的键不命中任何文档()
    {
        var filter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("不存在的键", AiMetadataOperators.NotEmpty),
        ]);

        var result = MetadataFilterEvaluator.Evaluate(Rows(), filter);

        Assert.True(result.Applied);
        Assert.Empty(result.DocumentIds);
    }

    [Fact]
    public void 键集合外的条件被忽略且不应用()
    {
        var filter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("category", AiMetadataOperators.Equal, "制度"),
        ]);

        var result = MetadataFilterEvaluator.Evaluate(Rows(), filter, ["level"]);

        Assert.False(result.Applied);
        Assert.Empty(result.DocumentIds);
    }

    [Fact]
    public void in与not_in按逗号拆分且大小写不敏感()
    {
        var inFilter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("category", AiMetadataOperators.In, "制度,报告"),
        ]);
        var notInFilter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("category", AiMetadataOperators.NotIn, "报告"),
        ]);

        Assert.Equal([1L, 2L, 3L], MetadataFilterEvaluator.Evaluate(Rows(), inFilter).DocumentIds.Order());
        Assert.Equal([1L, 2L], MetadataFilterEvaluator.Evaluate(Rows(), notInFilter).DocumentIds.Order());
    }

    [Fact]
    public void 数组值参与contains与empty判定()
    {
        var containsFilter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("tags", AiMetadataOperators.Contains, "人"),
        ]);
        var emptyFilter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("tags", AiMetadataOperators.Empty),
        ]);

        Assert.Equal([1L], MetadataFilterEvaluator.Evaluate(Rows(), containsFilter).DocumentIds);
        Assert.Equal([3L], MetadataFilterEvaluator.Evaluate(Rows(), emptyFilter).DocumentIds);
    }

    [Fact]
    public void 数值比较按数值语义而非字典序()
    {
        var filter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("year", AiMetadataOperators.GreaterThan, "2024"),
        ]);

        var result = MetadataFilterEvaluator.Evaluate(Rows(), filter);

        Assert.Equal([2L], result.DocumentIds);
    }

    [Fact]
    public void 空条件不应用过滤()
    {
        var result = MetadataFilterEvaluator.Evaluate(Rows(), new AiMetadataFilter([]));

        Assert.False(result.Applied);
    }
}
