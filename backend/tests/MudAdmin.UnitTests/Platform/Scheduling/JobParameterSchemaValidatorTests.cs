using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Platform.Scheduling.Execution;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 执行器参数语义契约校验器（GAP-5）：类型/必填/枚举/范围/格式/额外键六类判据，
/// 以及注册期自检（CustomSchedulable 必须声明可解析契约）。
/// </summary>
public sealed class JobParameterSchemaValidatorTests
{
    private const string FullSchema = """
                                       {
                                         "type": "object",
                                         "additionalProperties": false,
                                         "required": ["mode", "limit"],
                                         "properties": {
                                           "mode": { "type": "string", "enum": ["fast", "slow"] },
                                           "limit": { "type": "integer", "minimum": 1, "maximum": 100 },
                                           "ratio": { "type": "number", "minimum": 0.5 },
                                           "enabled": { "type": "boolean" },
                                           "tags": { "type": "array" },
                                           "payload": { "type": "object" },
                                           "code": { "type": "string", "pattern": "^[A-Z]{3}$" }
                                         }
                                       }
                                       """;

    [Fact]
    public void 无契约视为通过()
    {
        Assert.Empty(JobParameterSchemaValidator.Validate(null, "{\"a\":1}"));
        Assert.Empty(JobParameterSchemaValidator.Validate("  ", null));
    }

    [Fact]
    public void 非法契约JSON应在根节点报错()
    {
        var issues = JobParameterSchemaValidator.Validate("{ not json", "{}");

        var issue = Assert.Single(issues);
        Assert.Equal("$", issue.Path);
        Assert.Contains("不是合法 JSON", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 空参数等价于空对象通过必填报错()
    {
        var issues = JobParameterSchemaValidator.Validate(FullSchema, null);

        Assert.Contains(issues, item => item.Path == "$.mode" && item.Message.Contains("缺少必填参数", StringComparison.Ordinal));
        Assert.Contains(issues, item => item.Path == "$.limit");
    }

    [Fact]
    public void 参数必须是JSON对象()
    {
        var arrayIssues = JobParameterSchemaValidator.Validate(FullSchema, "[1,2]");
        Assert.Equal("$", Assert.Single(arrayIssues).Path);

        var scalarIssues = JobParameterSchemaValidator.Validate(FullSchema, "\"abc\"");
        Assert.Equal("$", Assert.Single(scalarIssues).Path);
    }

    [Fact]
    public void 参数不是合法JSON按对象报错处理()
    {
        var issues = JobParameterSchemaValidator.Validate(FullSchema, "{ 坏 ");

        Assert.Equal("$", Assert.Single(issues).Path);
        Assert.Contains("执行参数必须是 JSON 对象", Assert.Single(issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 类型不匹配应逐项报错()
    {
        var issues = JobParameterSchemaValidator.Validate(FullSchema, """
                                                                   {"mode": 1, "limit": "10", "ratio": "x",
                                                                    "enabled": "true", "tags": {}, "payload": []}
                                                                   """);

        Assert.Contains(issues, item => item.Path == "$.mode" && item.Message.Contains("string", StringComparison.Ordinal));
        Assert.Contains(issues, item => item.Path == "$.limit" && item.Message.Contains("integer", StringComparison.Ordinal));
        Assert.Contains(issues, item => item.Path == "$.ratio" && item.Message.Contains("number", StringComparison.Ordinal));
        Assert.Contains(issues, item => item.Path == "$.enabled" && item.Message.Contains("boolean", StringComparison.Ordinal));
        Assert.Contains(issues, item => item.Path == "$.tags" && item.Message.Contains("array", StringComparison.Ordinal));
        Assert.Contains(issues, item => item.Path == "$.payload" && item.Message.Contains("object", StringComparison.Ordinal));
    }

    [Fact]
    public void 类型检查通过后继续枚举与范围校验()
    {
        // mode 类型正确但不是合法枚举值：类型错误会短路，因此这里只应出现枚举问题
        var issues = JobParameterSchemaValidator.Validate(FullSchema,
            "{\"mode\":\"turbo\",\"limit\":1}");

        var issue = Assert.Single(issues);
        Assert.Equal("$.mode", issue.Path);
        Assert.Contains("只允许取值为 fast / slow", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 整数与小数应区分开()
    {
        var schema = "{\"type\":\"object\",\"properties\":{\"count\":{\"type\":\"integer\"}}}";

        Assert.Empty(JobParameterSchemaValidator.Validate(schema, "{\"count\":3}"));

        var issues = JobParameterSchemaValidator.Validate(schema, "{\"count\":3.5}");
        Assert.Equal("$.count", Assert.Single(issues).Path);
    }

    [Fact]
    public void 数值超出上下界应报错()
    {
        var issues = JobParameterSchemaValidator.Validate(FullSchema, "{\"mode\":\"fast\",\"limit\":0}");

        var issue = Assert.Single(issues);
        Assert.Equal("$.limit", issue.Path);
        Assert.Contains("不能小于", issue.Message, StringComparison.Ordinal);

        var upper = JobParameterSchemaValidator.Validate(FullSchema, "{\"mode\":\"fast\",\"limit\":101}");
        Assert.Contains(upper, item => item.Path == "$.limit" && item.Message.Contains("不能大于", StringComparison.Ordinal));

        var ratio = JobParameterSchemaValidator.Validate(FullSchema,
            "{\"mode\":\"fast\",\"limit\":1,\"ratio\":0.1}");
        Assert.Contains(ratio, item => item.Path == "$.ratio" && item.Message.Contains("不能小于", StringComparison.Ordinal));
    }

    [Fact]
    public void 字符串不匹配约定格式应报错()
    {
        var issues = JobParameterSchemaValidator.Validate(FullSchema,
            "{\"mode\":\"fast\",\"limit\":1,\"code\":\"abc\"}");

        var issue = Assert.Single(issues);
        Assert.Equal("$.code", issue.Path);
        Assert.Contains("不匹配约定格式", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 额外键在关闭additionalProperties时报错()
    {
        var issues = JobParameterSchemaValidator.Validate(FullSchema,
            "{\"mode\":\"fast\",\"limit\":1,\"unknown\":1}");

        var issue = Assert.Single(issues);
        Assert.Equal("$.unknown", issue.Path);
        Assert.Contains("不允许的参数键", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 未声明additionalProperties时允许额外键()
    {
        var schema = "{\"type\":\"object\",\"properties\":{\"mode\":{\"type\":\"string\"}}}";

        Assert.Empty(JobParameterSchemaValidator.Validate(schema, "{\"mode\":\"fast\",\"extra\":true}"));
    }

    [Fact]
    public void 完全合规的参数不报错()
    {
        var issues = JobParameterSchemaValidator.Validate(FullSchema, """
                                                                     {"mode":"slow","limit":50,"ratio":0.8,
                                                                      "enabled":true,"tags":["a"],"payload":{"k":1},
                                                                      "code":"ABC"}
                                                                     """);

        Assert.Empty(issues);
    }

    [Fact]
    public void 无参执行器的标准契约拒绝任何参数()
    {
        var issues = JobParameterSchemaValidator.Validate(JobParameterSchemaValidator.NoParametersSchema,
            "{\"x\":1}");

        var issue = Assert.Single(issues);
        Assert.Equal("$.x", issue.Path);
        Assert.Contains("不允许的参数键", issue.Message, StringComparison.Ordinal);

        Assert.Empty(JobParameterSchemaValidator.Validate(JobParameterSchemaValidator.NoParametersSchema, "{}"));
    }

    [Fact]
    public void 契约解析失败时自检应抛出()
    {
        Assert.False(JobParameterSchemaValidator.TryParseSchema("{ bad", out var schema, out var error));
        Assert.Null(schema);
        Assert.NotNull(error);

        Assert.True(JobParameterSchemaValidator.TryParseSchema("{\"type\":\"object\"}", out var parsed, out _));
        Assert.NotNull(parsed);
    }

    [Fact]
    public void 开放自定义调度的执行器必须声明可解析契约()
    {
        var descriptor = new JobExecutorDescriptor("probe", typeof(object), "mudadmin", "探针")
        {
            CustomSchedulable = true
        };

        var ex = Assert.Throws<InvalidOperationException>(() =>
            JobParameterSchemaValidator.EnsureDeclared(descriptor));
        Assert.Contains("ParamsSchema", ex.Message, StringComparison.Ordinal);

        var invalid = descriptor with { ParamsSchema = "{ bad" };
        Assert.Throws<InvalidOperationException>(() => JobParameterSchemaValidator.EnsureDeclared(invalid));

        var valid = descriptor with { ParamsSchema = "{\"type\":\"object\"}" };
        JobParameterSchemaValidator.EnsureDeclared(valid);
    }

    [Fact]
    public void 未开放自定义调度的执行器不做契约要求()
    {
        var descriptor = new JobExecutorDescriptor("internal", typeof(object), "mudadmin", null);

        JobParameterSchemaValidator.EnsureDeclared(descriptor);
    }
}
