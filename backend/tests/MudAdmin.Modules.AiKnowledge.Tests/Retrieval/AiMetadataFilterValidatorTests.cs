using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// PRD F5.3：元数据过滤条件的 schema/操作符/枚举取值校验。
/// 非法条件必须被拒绝并给出明确文案，不允许静默忽略。
/// </summary>
public class AiMetadataFilterValidatorTests
{
    private const string SchemaA = """[{"key":"密级","type":"string","enum":["公开","内部","秘密"]},{"key":"年份","type":"number"}]""";
    private const string SchemaB = """[{"key":"部门","type":"string"}]""";

    [Fact]
    public void 未声明Schema时任何条件都应拒绝()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("密级", "=", "公开")), []);

        var problem = Assert.Single(problems);
        Assert.Contains("未声明任何字段", problem);
    }

    [Fact]
    public void 字段不属于库级Schema时应拒绝并列出已声明字段()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("不存在的字段", "=", "x")), [SchemaA]);

        var problem = Assert.Single(problems);
        Assert.Contains("不存在的字段", problem);
        Assert.Contains("密级", problem);
        Assert.Contains("年份", problem);
    }

    [Fact]
    public void 多库预览应按字段名取并集校验()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("密级", "=", "公开"),
                new AiMetadataFilterCondition("部门", "contains", "研发")), [SchemaA, SchemaB]);

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("contains")]
    [InlineData("not contains")]
    [InlineData("not_contains")]
    [InlineData("in")]
    [InlineData("not in")]
    [InlineData("not_in")]
    [InlineData("start with")]
    [InlineData("starts with")]
    [InlineData("end with")]
    [InlineData("ends with")]
    [InlineData("empty")]
    [InlineData("not empty")]
    [InlineData("=")]
    [InlineData("==")]
    [InlineData("!=")]
    [InlineData("≠")]
    [InlineData(">")]
    [InlineData("<")]
    [InlineData(">=")]
    [InlineData("≥")]
    [InlineData("<=")]
    [InlineData("≤")]
    public void 合法操作符与别名应全部通过(string op)
    {
        var value = op is "in" or "not in" or "not_in" ? "公开" : null;
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("密级", op, value)), [SchemaA]);

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("~~")]
    [InlineData("like")]
    [InlineData("regex")]
    public void 未知操作符应拒绝(string actualOp)
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("密级", actualOp, "公开")), [SchemaA]);

        var problem = Assert.Single(problems);
        Assert.Contains("不受支持", problem);
        Assert.Contains(actualOp, problem);
    }

    [Fact]
    public void in操作符缺取值应拒绝()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("密级", "in", "  ")), [SchemaA]);

        var problem = Assert.Single(problems);
        Assert.Contains("in", problem);
        Assert.Contains("逗号分隔", problem);
    }

    [Fact]
    public void 枚举字段白名单内的取值应通过()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("密级", "in", "公开,内部")), [SchemaA]);

        Assert.Empty(problems);
    }

    [Fact]
    public void 枚举字段白名单外的取值应拒绝并列出可选值()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("密级", "=", "绝密")), [SchemaA]);

        var problem = Assert.Single(problems);
        Assert.Contains("枚举", problem);
        Assert.Contains("绝密", problem);
        Assert.Contains("公开", problem);
        Assert.Contains("秘密", problem);
    }

    [Fact]
    public void 枚举校验对in的多个取值逐项生效()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("密级", "in", "公开,绝密")), [SchemaA]);

        var problem = Assert.Single(problems);
        Assert.Contains("绝密", problem);
    }

    [Fact]
    public void 非枚举字段的任意取值不应被拒绝()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("年份", ">", "2020"),
                new AiMetadataFilterCondition("部门", "not empty")), [SchemaA, SchemaB]);

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("and")]
    [InlineData("AND")]
    [InlineData("or")]
    public void 合法逻辑连接词应通过(string? logic)
    {
        var filter = new AiMetadataFilter(
            [new AiMetadataFilterCondition("密级", "empty")], logic!);

        Assert.Empty(AiMetadataFilterValidator.Validate(filter, [SchemaA]));
    }

    [Fact]
    public void 非法逻辑连接词应拒绝()
    {
        var problems = AiMetadataFilterValidator.Validate(
            new AiMetadataFilter([new AiMetadataFilterCondition("密级", "empty")], "xor"), [SchemaA]);

        var problem = Assert.Single(problems);
        Assert.Contains("and 或 or", problem);
    }

    [Fact]
    public void 空字段名应拒绝()
    {
        var problems = AiMetadataFilterValidator.Validate(
            Filter(new AiMetadataFilterCondition("  ", "=", "公开")), [SchemaA]);

        var problem = Assert.Single(problems);
        Assert.Contains("字段名为空", problem);
    }

    [Fact]
    public void 空条件不应产生问题()
    {
        Assert.Empty(AiMetadataFilterValidator.Validate(null, [SchemaA]));
        Assert.Empty(AiMetadataFilterValidator.Validate(
            new AiMetadataFilter([], "and"), [SchemaA]));
    }

    [Fact]
    public void ValidateOrThrow应把问题聚合为400文案()
    {
        var exception = Assert.Throws<ServiceException>(() =>
            AiMetadataFilterValidator.ValidateOrThrow(
                Filter(new AiMetadataFilterCondition("密级", "=", "绝密"),
                    new AiMetadataFilterCondition("未知", "=", "x")),
                [SchemaA]));

        Assert.Contains("密级", exception.Message);
        Assert.Contains("未知", exception.Message);
    }

    private static AiMetadataFilter Filter(params AiMetadataFilterCondition[] conditions)
        => new(conditions, "and");
}
