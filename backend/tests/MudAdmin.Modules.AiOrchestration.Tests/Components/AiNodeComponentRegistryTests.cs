using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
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
            Element($$"""{"knowledgeIds":[{{string.Join(",", Enumerable.Repeat("1", 17))}}]}"""));
        Assert.Contains(oversized, issue => issue.Code == AiNodeParamIssueCodes.Range);
    }

    private static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
