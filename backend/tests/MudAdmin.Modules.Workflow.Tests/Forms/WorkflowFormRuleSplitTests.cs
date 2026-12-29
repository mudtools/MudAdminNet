using MudAdmin.Modules.Workflow.Application.Forms.Validation;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 表单规则拆分回归：规则类直接可调用且门面对外公开面不变，覆盖各规则的边界分支。
/// </summary>
public class WorkflowFormRuleSplitTests
{
    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void 门面词表属性应与规则类结果一致()
    {
        Assert.Equal(WorkflowFormSchemaValidator.AllowedTypes, WorkflowFormRuleValidator.AllowedControlTypes);
        Assert.Equal(WorkflowFormSchemaValidator.BillCodePropKeys, WorkflowFormRuleValidator.AllowedBillCodePropKeys);
        Assert.Equal(WorkflowFormControlRules.ControlMethods, WorkflowFormRuleValidator.DeclarativeControlMethods);
        Assert.Equal(WorkflowFormControlRules.ControlConditions,
            WorkflowFormRuleValidator.DeclarativeControlConditions);
        Assert.Equal(WorkflowFormValueRules.ValidationKeys, WorkflowFormRuleValidator.AllowedValidationKeys);
        Assert.Equal(WorkflowFormValueRules.ValidateModes, WorkflowFormRuleValidator.AllowedValidationModes);
        Assert.Equal(WorkflowFormValueRules.ValidateTypes, WorkflowFormRuleValidator.AllowedValidationTypes);
        Assert.Equal(WorkflowFormValueRules.ValidateTriggers, WorkflowFormRuleValidator.AllowedValidationTriggers);
        Assert.Equal(WorkflowFormCalculationEngine.CalculationKeys, WorkflowFormRuleValidator.AllowedCalculationKeys);
    }

    [Fact]
    public void 路径取值应支持字典与嵌套Json()
    {
        var data = new Dictionary<string, object?>
        {
            ["meta"] = new Dictionary<string, object?> { ["amount"] = 7 }
        };
        Assert.True(WorkflowFormRuleValidator.TryGetValueByPath(data, "meta.amount", out var value));
        Assert.Equal(7, value);

        var jsonData = new Dictionary<string, object?>
        {
            ["meta"] = Parse("{\"amount\":9}")
        };
        Assert.True(WorkflowFormValueRules.TryGetValueByPath(jsonData, "meta.amount", out var jsonValue));
        Assert.Equal(JsonValueKind.Number, ((JsonElement)jsonValue!).ValueKind);
    }

    [Fact]
    public void 路径拼接与隐藏前缀判定应稳定()
    {
        Assert.Equal("meta.amount", WorkflowFormFieldAccessor.JoinPath("meta", "amount"));
        Assert.Equal("amount", WorkflowFormFieldAccessor.JoinPath(null, "amount"));
        Assert.Equal("0.2", WorkflowFormFieldAccessor.AppendRowPath("0", 2));
        Assert.Equal("3", WorkflowFormFieldAccessor.AppendRowPath(string.Empty, 3));
        Assert.True(WorkflowFormFieldAccessor.IsPathHidden("meta.amount", ["meta"]));
        Assert.False(WorkflowFormFieldAccessor.IsPathHidden("metadata.amount", ["meta"]));
    }

    [Fact]
    public void 字段校验形状应拒绝未登记条目与越界范围()
    {
        var error = Assert.Throws<DomainException>(() => WorkflowFormValueRules.ValidateValidation(
            Parse("[{\"mode\":\"email\"}]"), "标题"));
        Assert.Contains("校验方式不支持", error.Message);

        error = Assert.Throws<DomainException>(() => WorkflowFormValueRules.ValidateValidation(
            Parse("[{\"min\":9,\"max\":2}]"), "标题"));
        Assert.Contains("最小值不能大于最大值", error.Message);
    }

    [Fact]
    public void 公式配置应拒绝Bean调用与非法表达式()
    {
        var error = Assert.Throws<DomainException>(
            () => WorkflowFormCalculationEngine.ValidateCalculate(Parse("{\"expr\":\"@bean.run()\"}"), "金额"));
        Assert.Contains("Bean", error.Message);

        error = Assert.Throws<DomainException>(
            () => WorkflowFormCalculationEngine.ValidateCalculate(Parse("{\"expr\":\"price *\"}"), "金额"));
        Assert.Contains("公式表达式非法", error.Message);
    }

    [Fact]
    public void 联动形状应拒绝未登记方法与条件()
    {
        var error = Assert.Throws<DomainException>(() => WorkflowFormControlRules.ValidateControl(
            Parse("[{\"value\":\"1\",\"rule\":[\"target\"],\"method\":\"handle\"}]"), "来源"));
        Assert.Contains("method 不支持", error.Message);

        error = Assert.Throws<DomainException>(() => WorkflowFormControlRules.ValidateControl(
            Parse("[{\"value\":\"1\",\"rule\":[\"target\"],\"condition\":\"like\"}]"), "来源"));
        Assert.Contains("condition 不支持", error.Message);

        error = Assert.Throws<DomainException>(() => WorkflowFormControlRules.ValidateControl(
            Parse("[{\"value\":\"1\",\"rule\":[]}]"), "来源"));
        Assert.Contains("非空字段数组", error.Message);
    }

    [Fact]
    public void 远程数据源键提取应容忍损坏内容()
    {
        Assert.Empty(WorkflowFormSchemaValidator.ExtractRemoteSourceKeys("{not-json"));
        Assert.Empty(WorkflowFormSchemaValidator.ExtractRemoteSourceKeys(
            "{\"schemaVersion\":1,\"rule\":\"deadbeef\"}"));
        Assert.Equal(["orderSource"], WorkflowFormSchemaValidator.ExtractRemoteSourceKeys(
            "{\"rule\":[{\"type\":\"remoteSelect\",\"field\":\"source\",\"props\":{\"sourceKey\":\"orderSource\"}}]}"));
    }

    [Fact]
    public void OssId应兼容数字与数字字符串()
    {
        Assert.True(WorkflowFormDataValidator.TryReadOssId(123L, out var id));
        Assert.Equal(123L, id);
        Assert.True(WorkflowFormRuleValidator.TryReadOssId("456", out id));
        Assert.Equal(456L, id);
        Assert.False(WorkflowFormRuleValidator.TryReadOssId("abc", out _));
    }

    [Fact]
    public void 公式重算应按依赖顺序产出结果()
    {
        const string Json = "{\"rule\":[" +
                             "{\"type\":\"inputNumber\",\"field\":\"price\"}," +
                             "{\"type\":\"inputNumber\",\"field\":\"quantity\"}," +
                             "{\"type\":\"inputNumber\",\"field\":\"total\"," +
                             "\"calculate\":{\"expr\":\"round(price * quantity, 2)\"}}]}";
        var data = new Dictionary<string, object?> { ["price"] = 2.5, ["quantity"] = 4 };
        WorkflowFormCalculationEngine.ApplyCalculations(Json, data);
        Assert.Equal(10m, data["total"]);
    }

    [Fact]
    public void 严格模式公式提交值不一致应拒绝且隐藏字段跳过重算()
    {
        const string Json = "{\"rule\":[{\"type\":\"inputNumber\",\"field\":\"total\"," +
                             "\"calculate\":{\"expr\":\"price * 2\",\"strict\":true}}]}";
        var error = Assert.Throws<DomainException>(() =>
            WorkflowFormRuleValidator.ApplyCalculations(Json,
                new Dictionary<string, object?> { ["price"] = 2, ["total"] = 5 }));
        Assert.Contains("与提交值不一致", error.Message);

        var hidden = new Dictionary<string, object?> { ["price"] = 2, ["total"] = 5 };
        WorkflowFormRuleValidator.ApplyCalculations(Json, hidden, ["total"]);
        // 隐藏字段跳过重算，保留提交原值（不被写成重算结果）
        Assert.Equal(5, hidden["total"]);
    }

    [Fact]
    public void 归一化与空值判定应覆盖标量形态()
    {
        Assert.Null(WorkflowFormValueRules.NormalizeControlValue(Parse("null")));
        Assert.Equal(3m, WorkflowFormValueRules.NormalizeControlValue(Parse("3")));
        Assert.True(WorkflowFormValueRules.IsEmpty(Parse("[]")));
        Assert.True(WorkflowFormValueRules.IsEmpty("  "));
        Assert.False(WorkflowFormValueRules.IsEmpty(Parse("{}")));
    }
}
