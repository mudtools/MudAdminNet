using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Domain.Conditions;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>锁定旧 DSL/表达式兼容语义，并与 formData/AST 严格类型边界对照。</summary>
public class LegacyWorkflowConditionRegressionTests
{
    [Theory]
    [InlineData("#leaveDays")]
    [InlineData("$leaveDays")]
    public void 旧DSL_应兼容井号与美元符号变量(string reference)
    {
        var variables = new Dictionary<string, object?> { ["leaveDays"] = 5 };
        WorkflowCondition.Validate($"eq@@{reference}|5");
        Assert.True(WorkflowCondition.Evaluate($"eq@@{reference}|5", variables));
    }

    [Fact]
    public void 旧DSL_数字字符串应按数值排序()
    {
        var variables = new Dictionary<string, object?> { ["leaveDays"] = "10" };
        Assert.True(WorkflowCondition.Evaluate("gt@@leaveDays|2", variables));
        Assert.True(WorkflowCondition.Evaluate("lt@@leaveDays|20", variables));
        Assert.False(WorkflowCondition.Evaluate("gt@@leaveDays|abc", variables));
    }

    [Fact]
    public void 旧DSL_日期形态字符串必须保持严格字符串语义()
    {
        var variables = new Dictionary<string, object?> { ["day"] = "2026-02-01T00:00:00Z" };
        Assert.True(WorkflowCondition.Evaluate("eq@@day|2026-02-01T00:00:00Z", variables));
        Assert.False(WorkflowCondition.Evaluate("eq@@day|2026-02-01T00:00:00+00:00", variables));
        Assert.False(WorkflowCondition.Evaluate("gt@@day|2026-01-01", variables));
    }

    [Theory]
    [InlineData("approved == \"true\"", true)]
    [InlineData("approved != \"true\"", false)]
    [InlineData("spel@@approved == 'true'", true)]
    [InlineData("snel@@approved == 'true'", true)]
    [InlineData("default@@approved == 'true'", true)]
    public void 旧表达式_布尔与字符串等值应保持兼容(string condition, bool expected)
        => Assert.Equal(expected, WorkflowCondition.Evaluate(condition,
            new Dictionary<string, object?> { ["approved"] = true }));

    [Fact]
    public void 直接表达式_应识别数组下标()
    {
        var variables = new Dictionary<string, object?>
        {
            ["items"] = new[] { new Dictionary<string, object?> { ["amount"] = 10m } }
        };
        Assert.True(WorkflowCondition.EvaluateExpression("#items[0].amount == 10", variables));
        Assert.True(WorkflowCondition.EvaluateExpression("items[0].amount > 2", variables));
    }

    [Fact]
    public void formData与AST_严格类型语义不应被旧兼容逻辑破坏()
    {
        var variables = new Dictionary<string, object?>
        {
            ["formData"] = new Dictionary<string, object?> { ["amount"] = 10m, ["approved"] = true }
        };
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.Evaluate("eq@@formData.amount|\"10\"", variables));
        Assert.Throws<DomainException>(() =>
            WorkflowCondition.EvaluateExpression("formData.approved == 1", variables));
        var ast = "condition-v1@@" + JsonSerializer.Serialize(new
        {
            op = "compare", field = "formData.amount", @operator = "eq", value = "10"
        });
        Assert.Throws<DomainException>(() => WorkflowCondition.Evaluate(ast, variables));
    }

    [Fact]
    public void AST_日期字符串仍按严格日期语义归一()
    {
        var ast = "condition-v1@@" + JsonSerializer.Serialize(new
        {
            op = "compare", field = "formData.day", @operator = "eq", value = "2026-02-01T00:00:00+00:00"
        });
        Assert.True(WorkflowCondition.Evaluate(ast, new Dictionary<string, object?>
        {
            ["formData"] = new Dictionary<string, object?> { ["day"] = "2026-02-01T00:00:00Z" }
        }));
    }
}
