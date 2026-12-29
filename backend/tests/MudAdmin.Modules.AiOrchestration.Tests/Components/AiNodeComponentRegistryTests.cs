using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Tests;

/// <summary>组件描述符注册表：内置节点（含 代码节点）的存在性、唯一性与参数 schema 约束。</summary>
public sealed class AiNodeComponentRegistryTests
{
    private readonly AiNodeComponentRegistry _registry = new();

    [Fact]
    public void 应登记全部内置节点类型且类型唯一()
    {
        var types = _registry.List().Select(static descriptor => descriptor.Type).ToList();

        Assert.Equal(16, types.Count);
        Assert.Equal(types.Count, types.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(AiNodeTypes.Begin, types);
        Assert.Contains(AiNodeTypes.Llm, types);
        Assert.Contains(AiNodeTypes.Agent, types);
        Assert.Contains(AiNodeTypes.Retrieval, types);
        Assert.Contains(AiNodeTypes.Tool, types);
        Assert.Contains(AiNodeTypes.Code, types);
        Assert.Contains(AiNodeTypes.Condition, types);
        Assert.Contains(AiNodeTypes.Switch, types);
        Assert.Contains(AiNodeTypes.Categorize, types);
        Assert.Contains(AiNodeTypes.Scored, types);
        Assert.Contains(AiNodeTypes.Variable, types);
        Assert.Contains(AiNodeTypes.Message, types);
        Assert.Contains(AiNodeTypes.UserFillUp, types);
        Assert.Contains(AiNodeTypes.Approval, types);
        Assert.Contains(AiNodeTypes.Loop, types);
        Assert.Contains(AiNodeTypes.Parallel, types);
    }

    [Fact]
    public void Find_未知类型返回_null_且大小写敏感()
    {
        Assert.NotNull(_registry.Find(AiNodeTypes.Llm));
        Assert.Null(_registry.Find("mystery"));
        Assert.Null(_registry.Find("llm"));
        Assert.Null(_registry.Find(null!));
    }

    [Fact]
    public void List_结果稳定有序且描述符不可变引用()
    {
        var first = _registry.List();
        var second = _registry.List();

        Assert.Equal(first, second);
        Assert.True(first.SequenceEqual(second));
    }

    [Fact]
    public void 描述符必填能力与流式标记应符合组件契约()
    {
        Assert.Contains(_registry.Find(AiNodeTypes.Llm)!.RequiredCapabilities, capability => capability == "text");
        Assert.Contains(_registry.Find(AiNodeTypes.Agent)!.RequiredCapabilities, capability => capability == "agent");
        Assert.Contains(_registry.Find(AiNodeTypes.Tool)!.RequiredCapabilities, capability => capability == "tools");

        Assert.True(_registry.Find(AiNodeTypes.Llm)!.SupportsStreaming);
        Assert.False(_registry.Find(AiNodeTypes.Retrieval)!.SupportsStreaming);
    }

    [Fact]
    public void 人工节点与消息节点应声明终态参数()
    {
        foreach (var type in new[] { AiNodeTypes.Message, AiNodeTypes.UserFillUp, AiNodeTypes.Approval })
        {
            var schema = _registry.Find(type)!.ParamSchema;
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(schema));
            var terminal = document.RootElement.GetProperty("properties").GetProperty("terminal");
            Assert.Equal(JsonValueKind.Object, terminal.ValueKind);
        }
    }

    [Fact]
    public void ParseSchema_非法_json_应抛异常()
    {
        Assert.ThrowsAny<JsonException>(() => AiNodeComponentRegistry.ParseSchema("{ not json"));
    }

    [Fact]
    public void 参数校验应覆盖必填_未声明_类型_枚举_区间()
    {
        using var schema = JsonDocument.Parse("""
        {"type":"object","additionalProperties":false,"required":["name"],
         "properties":{"name":{"type":"string","minLength":2},"level":{"type":"integer","minimum":1,"maximum":3},
                       "mode":{"type":"string","enum":["a","b"]}}}
        """);

        var empty = AiNodeParamSchema.Validate(schema.RootElement.Clone(), null);
        Assert.Contains(empty, issue => issue.Code == AiNodeParamIssueCodes.Required);

        var unknown = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"name":"ok","extra":1}"""));
        Assert.Contains(unknown, issue => issue.Code == AiNodeParamIssueCodes.Unknown);

        var wrongType = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"name":3}"""));
        Assert.Contains(wrongType, issue => issue.Code == AiNodeParamIssueCodes.Type);

        var outOfRange = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"name":"ok","level":9}"""));
        Assert.Contains(outOfRange, issue => issue.Code == AiNodeParamIssueCodes.Range);

        var badEnum = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"name":"ok","mode":"z"}"""));
        Assert.Contains(badEnum, issue => issue.Code == AiNodeParamIssueCodes.Range);

        var valid = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"name":"ok","level":2,"mode":"a"}"""));
        Assert.Empty(valid);
    }

    [Fact]
    public void 参数校验应覆盖数组条数上下限()
    {
        using var schema = JsonDocument.Parse("""
        {"type":"object","properties":{"ids":{"type":"array","items":{"type":"integer"},
         "minItems":1,"maxItems":2}}}
        """);

        var empty = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"ids":[]}"""));
        Assert.Contains(empty, issue => issue.Code == AiNodeParamIssueCodes.Range && issue.Message.Contains("少于", StringComparison.Ordinal));

        var oversized = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"ids":[1,2,3]}"""));
        Assert.Contains(oversized, issue => issue.Code == AiNodeParamIssueCodes.Range && issue.Message.Contains("多于", StringComparison.Ordinal));

        var valid = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"ids":[7]}"""));
        Assert.Empty(valid);
    }

    [Fact]
    public void 检索节点knowledgeIds超上限应在编译期报RANGE()
    {
        var descriptor = _registry.Find(AiNodeTypes.Retrieval)!;
        using var schema = JsonDocument.Parse(JsonSerializer.Serialize(descriptor.ParamSchema));
        var oversized = AiNodeParamSchema.Validate(schema.RootElement.Clone(),
            Element($$"""{"knowledgeIds":[{{string.Join(",", Enumerable.Repeat("\"1\"", 17))}}]}"""));
        Assert.Contains(oversized, issue => issue.Code == AiNodeParamIssueCodes.Range);
    }

    [Fact]
    public void 全量描述符字段元数据与x_ui闭集约束应符合规范()
    {
        foreach (var descriptor in _registry.List())
        {
            var root = descriptor.ParamSchema;
            var properties = root.GetProperty("properties");
            foreach (var property in properties.EnumerateObject())
            {
                Assert.False(string.IsNullOrWhiteSpace(property.Value.GetProperty("title").GetString()),
                    $"{descriptor.Type}.{property.Name} 缺少 title");
                Assert.False(string.IsNullOrWhiteSpace(property.Value.GetProperty("description").GetString()),
                    $"{descriptor.Type}.{property.Name} 缺少 description");
                AssertFieldUi(property.Value, properties);
            }
        }
    }

    [Fact]
    public void longId格式应接受非负整数字符串并拒绝数字负数与小数与非数字()
    {
        var descriptor = _registry.Find(AiNodeTypes.Agent)!;
        var schema = descriptor.ParamSchema.Clone();

        var valid = AiNodeParamSchema.Validate(schema,
            Element("""{"modelKey":"m","systemInstruction":"s","subAgentIds":["123","0"],"mcpServerIds":["456"]}"""));
        Assert.Empty(valid);

        var numbers = AiNodeParamSchema.Validate(schema,
            Element("""{"modelKey":"m","systemInstruction":"s","subAgentIds":[123]}"""));
        Assert.Contains(numbers, issue => issue.Code == AiNodeParamIssueCodes.Type && issue.Path == issue.Field);

        var invalid = AiNodeParamSchema.Validate(schema,
            Element("""{"modelKey":"m","systemInstruction":"s","subAgentIds":["-1","1.5","abc"]}"""));
        Assert.Equal(3, invalid.Count(item => item.Code == AiNodeParamIssueCodes.Range));
    }

    [Fact]
    public void additionalProperties对象schema应校验未声明键值且问题路径完整()
    {
        using var schema = JsonDocument.Parse("""{"type":"object","additionalProperties":{"type":"string"}}""");
        var issues = AiNodeParamSchema.Validate(schema.RootElement.Clone(), Element("""{"left":"a","right":12}"""));

        var issue = Assert.Single(issues);
        Assert.Equal(AiNodeParamIssueCodes.Type, issue.Code);
        Assert.Equal("$.right", issue.Path);
        Assert.Equal(issue.Path, issue.Field);

        using var requiredSchema = JsonDocument.Parse("""{"type":"object","required":["modelKey"],"properties":{}}""");
        var missing = Assert.Single(AiNodeParamSchema.Validate(requiredSchema.RootElement.Clone(), Element("{}")));
        Assert.Equal("$.modelKey", missing.Path);
        Assert.Equal(missing.Path, missing.Field);
    }

    [Fact]
    public void inputMap值非字符串应按additionalProperties对象schema报TYPE()
    {
        var schema = AiNodeComponentRegistry.ParseSchema("""{"inputMap":{"type":"object","additionalProperties":{"type":"string"}}}""");
        var inputMapSchema = schema.GetProperty("inputMap").Clone();
        var issues = AiNodeParamSchema.Validate(inputMapSchema, Element("""{"left":"a","right":123}"""));

        var issue = Assert.Single(issues);
        Assert.Equal(AiNodeParamIssueCodes.Type, issue.Code);
        Assert.Equal("$.right", issue.Path);
        Assert.Equal(issue.Path, issue.Field);
    }

    private static void AssertFieldUi(JsonElement field, JsonElement properties)
    {
        if (!field.TryGetProperty("x-ui", out var ui))
        {
            return;
        }

        Assert.Equal(JsonValueKind.Object, ui.ValueKind);
        if (ui.TryGetProperty("widget", out var widget))
        {
            Assert.Contains(widget.GetString()!, AiNodeUiWidgets.All);
        }
        if (ui.TryGetProperty("group", out var group))
        {
            Assert.Contains(group.GetString()!, AiNodeUiWidgets.Groups);
        }
        if (ui.TryGetProperty("rows", out var rows))
        {
            Assert.True(rows.GetInt32() > 0);
        }
        if (ui.TryGetProperty("enumLabels", out var labels))
        {
            var allowed = field.GetProperty("enum").EnumerateArray().Select(static item => item.GetString()).ToHashSet(StringComparer.Ordinal);
            Assert.All(labels.EnumerateObject(), item => Assert.Contains(item.Name, allowed));
        }
        if (ui.TryGetProperty("visibleWhen", out var visibleWhen))
        {
            var target = visibleWhen.GetProperty("param").GetString();
            Assert.NotNull(target);
            Assert.True(properties.TryGetProperty(target, out var targetField));
            Assert.True(visibleWhen.TryGetProperty("in", out var inValues) && inValues.ValueKind == JsonValueKind.Array);
            Assert.True(targetField.TryGetProperty("enum", out var targetEnum));
            var allowedValues = targetEnum.EnumerateArray().Select(static item => item.GetString()).ToHashSet(StringComparer.Ordinal);
            Assert.All(inValues.EnumerateArray(), item => Assert.Contains(item.GetString(), allowedValues));
        }
    }

    private static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
