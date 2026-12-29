using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.AI;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 字段结构投影（AI 工具口径）：隐藏字段不外泄、表单必填与节点权限叠加、选项超量截断并给出 hint。
/// </summary>
public sealed class WorkflowAiSchemaTests
{
    private const string Schema = """
        {
          "rule": [
            { "type": "input", "field": "reason", "title": "事由", "validate": [{ "required": true }] },
            {
              "type": "radio", "field": "level", "title": "级别",
              "options": [ { "label": "L0", "value": 0 } ]
            },
            {
              "type": "checkbox", "field": "tags", "title": "标签",
              "props": { "multiple": true },
              "options": [ { "label": "T0", "value": 0 } ]
            },
            {
              "type": "datePicker", "field": "range", "title": "区间",
              "props": { "type": "daterange" }
            },
            { "type": "switch", "field": "urgent", "title": "紧急" },
            { "type": "subForm", "field": "details", "title": "明细" },
            { "type": "billCode", "field": "billCode", "title": "单据编号" }
          ]
        }
        """;

    private static readonly Dictionary<string, string> EmptyPermissions =
        new(StringComparer.Ordinal);

    [Fact]
    public void 隐藏字段不返回且权限必填叠加到表单字段()
    {
        var fields = WorkflowFormRuleValidator.ExtractFields(Schema);
        var permissions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["urgent"] = WorkflowFormFieldPermissionConfig.Hidden,
            ["reason"] = WorkflowFormFieldPermissionConfig.Readonly,
            ["tags"] = WorkflowFormFieldPermissionConfig.Required
        };

        var (projected, hint) = WorkflowAiSchema.ProjectFields(fields, permissions);

        Assert.DoesNotContain(projected, field => field.Name == "urgent");
        Assert.Equal(6, projected.Count);
        var reason = projected.Single(field => field.Name == "reason");
        Assert.True(reason.Required);
        Assert.True(reason.Readonly);
        var tags = projected.Single(field => field.Name == "tags");
        Assert.True(tags.Required);
        Assert.Null(hint);
    }

    [Fact]
    public void 服务端托管字段只读且选项超过上限时截断并提示()
    {
        var optionsJson = string.Join(",", Enumerable.Range(0, 55)
            .Select(index => $$"""{"label":"选项{{index}}","value":"v{{index}}"}"""));
        var schema = $$"""
            {
              "rule": [
                { "type": "select", "field": "big", "title": "大选项", "options": [{{optionsJson}}] },
                { "type": "billCode", "field": "billCode", "title": "单据编号" }
              ]
            }
            """;
        var fields = WorkflowFormRuleValidator.ExtractFields(schema);

        var (projected, hint) = WorkflowAiSchema.ProjectFields(fields, EmptyPermissions);

        var big = projected.Single(field => field.Name == "big");
        Assert.Equal(WorkflowAiSchema.MaxOptions, big.Options!.Count);
        Assert.NotNull(hint);
        var billCode = projected.Single(field => field.Name == "billCode");
        Assert.True(billCode.Readonly);
    }

    [Theory]
    [InlineData("radio", "singleSelect")]
    [InlineData("checkbox", "multiSelect")]
    [InlineData("inputNumber", "number")]
    [InlineData("switch", "boolean")]
    public void 字段类型描述按值形状归一(string controlType, string expectedType)
    {
        var schema = $$"""
            { "rule": [ { "type": "{{controlType}}", "field": "f", "title": "字段" } ] }
            """;

        var (projected, _) = WorkflowAiSchema.ProjectFields(
            WorkflowFormRuleValidator.ExtractFields(schema), EmptyPermissions);

        Assert.Equal(expectedType, projected[0].Type);
    }

    [Fact]
    public void 日期区间字段标注为DateRange()
    {
        var schema = "{\"rule\":[{\"type\":\"datePicker\",\"field\":\"range\",\"title\":\"区间\","
                     + "\"props\":{\"type\":\"daterange\"}}]}";

        var projected = WorkflowAiSchema.ProjectFields(
            WorkflowFormRuleValidator.ExtractFields(schema), EmptyPermissions).Fields;

        Assert.Equal("dateRange", projected[0].Type);
    }
}
