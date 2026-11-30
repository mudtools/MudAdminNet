using System.Text.Json;

using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Domain.Conditions;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>condition-v1 AST 的解析、类型化求值、序列化与安全限制。</summary>
public sealed class WorkflowConditionAstTests
{
    private static readonly string[] DateRangeValues = ["2026-02-01", "2026-02-28"];

    [Fact]
    public void 单比较与WorkflowCondition分派()
    {
        var condition = Envelope(Compare("formData.amount", "gt", "5"));

        Assert.True(WorkflowCondition.Evaluate(condition, Variables()));
        Assert.False(WorkflowCondition.Evaluate(Envelope(Compare("formData.amount", "lt", "5")), Variables()));
        WorkflowCondition.Validate(condition);
    }

    [Fact]
    public void all_any嵌套与短路求值()
    {
        var all = Envelope(Group("all",
            Compare("formData.amount", "ge", "10"),
            Group("any",
                Compare("formData.approved", "eq", "true"),
                Compare("formData.note", "like", "\"请假\""))));
        var any = Envelope(Group("any",
            Compare("formData.amount", "gt", "100"),
            Compare("formData.approved", "eq", "true"),
            Compare("formData.amount", "gt", "\"类型损坏\"")));

        Assert.True(WorkflowConditionAst.Parse(all).Evaluate(Variables()));
        // 右侧类型损坏不应在左侧命中后被求值。
        Assert.True(WorkflowConditionAst.Parse(any).Evaluate(Variables()));
    }

    [Fact]
    public void 对象成员数组下标与JsonElement数据()
    {
        var variables = Variables();
        Assert.True(WorkflowConditionAst.Parse(Envelope(Compare("formData.details.amount", "eq", "20")))
            .Evaluate(variables));
        Assert.True(WorkflowConditionAst.Parse(Envelope(Compare("formData.items[1].amount", "gt", "9")))
            .Evaluate(variables));

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(variables));
        var jsonVariables = new Dictionary<string, object?>
        {
            ["formData"] = document.RootElement.GetProperty("formData")
        };
        var path = WorkflowConditionPath.Parse("formData.items[0].approved");
        Assert.True(path.TryResolve(jsonVariables, out var resolved));
        Assert.Equal(JsonValueKind.False, Assert.IsType<JsonElement>(resolved).ValueKind);
        Assert.True(WorkflowConditionValue.FromObject(resolved).Compare(
            WorkflowConditionOperators.Equal, WorkflowConditionValue.FromObject(false)));
        Assert.True(WorkflowConditionAst.Parse(Envelope(Compare("formData.items[0].approved", "eq", "false")))
            .Evaluate(jsonVariables));
    }

    [Theory]
    [InlineData("formData.amount", "eq", "10", true)]
    [InlineData("formData.amount", "ne", "10", false)]
    [InlineData("formData.approved", "eq", "true", true)]
    [InlineData("formData.approved", "ne", "false", true)]
    [InlineData("formData.note", "like", "\"请假\"", true)]
    [InlineData("formData.note", "notLike", "\"出差\"", true)]
    [InlineData("formData.day", "eq", "\"2026-02-01\"", true)]
    [InlineData("formData.day", "gt", "\"2026-01-01\"", true)]
    [InlineData("formData.day", "le", "\"2026-02-01\"", true)]
    public void 数字布尔日期字符串比较(string field, string op, string value, bool expected)
        => Assert.Equal(expected, WorkflowConditionAst.Parse(Envelope(Compare(field, op, value)))
            .Evaluate(Variables()));

    [Fact]
    public void 日期等值按日历日期比较且拒绝损坏值()
    {
        var variables = Variables();
        variables["formData"] = new Dictionary<string, object?>
        {
            ["day"] = "2026-02-01T00:00:00Z"
        };

        Assert.True(WorkflowConditionAst.Parse(Envelope(Compare("formData.day", "eq", "\"2026-02-01T00:00:00+00:00\"")))
            .Evaluate(variables));
        var ex = Assert.Throws<DomainException>(() =>
            WorkflowConditionAst.Parse(Envelope(Compare("formData.day", "gt", "\"not-a-date\""))).Evaluate(variables));
        Assert.Contains("日期条件值格式非法", ex.Message);
    }

    [Theory]
    [InlineData("in", "[\"b\",\"c\"]", true)]
    [InlineData("notIn", "[\"c\"]", true)]
    [InlineData("in", "[\"c\"]", false)]
    [InlineData("notIn", "[\"a\"]", false)]
    public void 集合运算保留元素类型(string op, string value, bool expected)
        => Assert.Equal(expected, WorkflowConditionAst.Parse(Envelope(Compare("formData.tags", op, value)))
            .Evaluate(Variables()));

    [Theory]
    [InlineData("between", true)]
    [InlineData("notBetween", false)]
    public void 日期区间运算(string op, bool expected)
    {
        var value = WorkflowConditionValue.FromObject(DateRangeValues);
        Assert.Equal(WorkflowConditionValueKind.Text, value.Items[0].Kind);
        Assert.Equal(WorkflowConditionValueKind.Text, value.Items[1].Kind);
        Assert.Equal(expected, WorkflowConditionAst.Parse(Envelope(Compare("formData.range", op,
                "[\"2026-02-01\",\"2026-02-28\"]")))
            .Evaluate(Variables()));
    }

    [Fact]
    public void 缺失字段与数组越界不命中()
    {
        Assert.False(WorkflowConditionAst.Parse(Envelope(Compare("formData.missing", "eq", "1")))
            .Evaluate(Variables()));
        Assert.False(WorkflowConditionAst.Parse(Envelope(Compare("formData.items[9].amount", "eq", "1")))
            .Evaluate(Variables()));
    }

    [Fact]
    public void 标量结构损坏与对象数组直接比较应拒绝()
    {
        var variables = Variables();
        Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(Envelope(Compare("formData.amount.foo", "eq", "1")))
            .Evaluate(variables));
        Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(Envelope(Compare("formData.amount[0]", "eq", "1")))
            .Evaluate(variables));
        Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(Envelope(Compare("formData.details", "eq", "1")))
            .Evaluate(variables));
        Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(Envelope(Compare("formData.tags", "eq", "\"a\"")))
            .Evaluate(variables));
    }

    [Theory]
    [InlineData("formData.amount", "eq", "\"10\"")]
    [InlineData("formData.approved", "eq", "1")]
    [InlineData("formData.tags", "in", "[\"a\",1]")]
    public void 比较类型损坏应拒绝(string field, string op, string value)
        => Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(Envelope(Compare(field, op, value)))
            .Evaluate(Variables()));

    [Theory]
    [InlineData("amount")]
    [InlineData("formData")]
    [InlineData("formData.items[-1].amount")]
    [InlineData("formData.__proto__.value")]
    [InlineData("formData.constructor.value")]
    [InlineData("formData.items[0]amount")]
    public void 非法路径应拒绝(string field)
        => Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(Envelope(Compare(field, "eq", "1"))));

    [Theory]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.amount\",\"operator\":\"contains\",\"value\":1}")]
    [InlineData("{\"op\":\"unknown\"}")]
    [InlineData("{\"op\":\"all\",\"children\":[]}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.amount\",\"operator\":\"eq\"}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.amount\",\"operator\":\"eq\",\"value\":1,\"extra\":true}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.amount\",\"operator\":\"eq\",\"value\":{}}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.amount\",\"operator\":\"eq\",\"value\":null}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.amount\",\"operator\":\"eq\",\"value\":[1]}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.tags\",\"operator\":\"in\",\"value\":[]}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.tags\",\"operator\":\"in\",\"value\":[[\"a\"]]}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.range\",\"operator\":\"between\",\"value\":[1]}")]
    [InlineData("{\"op\":\"compare\",\"field\":\"formData.amount\",\"operator\":\"eq\",\"value\":1e9999}")]
    public void 非法节点运算符与值应拒绝(string json)
        => Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(Envelope(json)));

    [Fact]
    public void 深度5通过_深度6拒绝()
    {
        var leaf = Compare("formData.amount", "eq", "10");
        Assert.NotNull(WorkflowConditionAst.Parse(Envelope(Nest(4, leaf))));
        var ex = Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(Envelope(Nest(5, leaf))));
        Assert.Contains("深度", ex.Message);
    }

    [Fact]
    public void 每组20子项通过_21子项拒绝()
    {
        var children = Enumerable.Range(0, 20).Select(_ => Compare("formData.amount", "eq", "10")).ToArray();
        Assert.NotNull(WorkflowConditionAst.Parse(Envelope(Group("all", children))));
        var ex = Assert.Throws<DomainException>(() =>
            WorkflowConditionAst.Parse(Envelope(Group("all", [.. children, Compare("formData.amount", "eq", "10")]))));
        Assert.Contains("20", ex.Message);
    }

    [Fact]
    public void 总节点100通过_101节点拒绝()
    {
        var leaf = (WorkflowConditionCompare)WorkflowConditionAst.Parse(Envelope(Compare("formData.amount", "eq", "10")));
        WorkflowConditionAst Exactly(int groups, int tail)
            => new WorkflowConditionGroup("all",
                [.. Enumerable.Range(0, groups).Select(_ => new WorkflowConditionGroup("all",
                    Enumerable.Repeat(leaf, 20).ToList())), .. Enumerable.Repeat<WorkflowConditionAst>(leaf, tail)]);

        var allowed = Exactly(4, 15); // 1 + 4*(1+20) + 15 = 100
        Assert.Equal(100, Count(allowed));
        WorkflowConditionAst.EnsureLimits(allowed);

        var ex = Assert.Throws<DomainException>(() => WorkflowConditionAst.EnsureLimits(Exactly(4, 16)));
        Assert.Contains("节点总数", ex.Message);
    }

    [Fact]
    public void 序列化紧凑且可往返()
    {
        var source = WorkflowConditionAst.Parse(Envelope(Group("any",
            Compare("formData.amount", "ge", "10"),
            Compare("formData.approved", "eq", "true"))));
        var text = source.Serialize();
        var roundTrip = WorkflowConditionAst.Parse(text);

        Assert.Equal(text, roundTrip.Serialize());
        Assert.DoesNotContain("\n", text);
        Assert.DoesNotContain(": ", text);
        Assert.True(roundTrip.Evaluate(Variables()));
    }

    [Fact]
    public void 序列化体积限制()
    {
        var json = Envelope(Compare("formData.note", "eq", "\"" + new string('x', 3900) + "\""));
        Assert.True(json.Length > WorkflowConditionAst.MaxSerializedLength);
        Assert.Throws<DomainException>(() => WorkflowConditionAst.Parse(json));
    }

    private static int Count(WorkflowConditionAst node) => node switch
    {
        WorkflowConditionGroup group => 1 + group.Children.Sum(Count),
        _ => 1
    };

    private static string Nest(int groups, string leaf)
    {
        var json = leaf;
        for (var index = 0; index < groups; index++)
        {
            json = Group("all", json);
        }
        return json;
    }

    private static string Compare(string field, string op, string valueJson)
        => $"{{\"op\":\"compare\",\"field\":\"{field}\",\"operator\":\"{op}\",\"value\":{valueJson}}}";

    private static string Group(string op, params string[] children)
        => $"{{\"op\":\"{op}\",\"children\":[{string.Join(',', children)}]}}";

    private static string Envelope(string json)
        => WorkflowConditionAst.Prefix + "@@" + json;

    private static Dictionary<string, object?> Variables() => new(StringComparer.Ordinal)
    {
        ["formData"] = new Dictionary<string, object?>
        {
            ["amount"] = 10m,
            ["approved"] = true,
            ["day"] = "2026-02-01",
            ["note"] = "家庭请假",
            ["details"] = new Dictionary<string, object?> { ["amount"] = 20m },
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["amount"] = 5m, ["approved"] = false },
                new Dictionary<string, object?> { ["amount"] = 20m }
            },
            ["tags"] = new[] { "a", "b" },
            ["range"] = new[] { "2026-02-01", "2026-02-28" }
        }
    };
}
