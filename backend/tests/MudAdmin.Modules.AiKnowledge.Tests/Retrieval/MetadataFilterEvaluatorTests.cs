using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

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
    public void 键缺失等价于空值集合只命中empty()
    {
        var emptyFilter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("不存在的键", AiMetadataOperators.Empty),
        ]);
        var notEqualFilter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("不存在的键", AiMetadataOperators.NotEqual, "公开"),
        ]);

        // 抽取失败落空对象的文档同样按"所有键都没有值"处理，empty 必须命中，否则该操作符永远筛不出东西。
        Assert.Equal([1L, 2L, 3L], MetadataFilterEvaluator.Evaluate(Rows(), emptyFilter).DocumentIds.Order());
        // 否定类操作符对缺失键一律不命中：只收窄、不放宽。
        Assert.Empty(MetadataFilterEvaluator.Evaluate(Rows(), notEqualFilter).DocumentIds);
    }

    [Fact]
    public void 元数据缺失或非法的文档按空对象求值()
    {
        IReadOnlyList<AiKnowledgeDocumentMetaRow> rows =
        [
            new(1, 10, null),
            new(2, 10, "不是 JSON"),
            new(3, 10, """{"level":"公开"}"""),
        ];
        var emptyFilter = new AiMetadataFilter(
        [
            new AiMetadataFilterCondition("level", AiMetadataOperators.Empty),
        ]);

        Assert.Equal([1L, 2L], MetadataFilterEvaluator.Evaluate(rows, emptyFilter).DocumentIds.Order());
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
