using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 表单公式（rule.calculate）：保存期白名单/引用/循环校验与发起办理时的服务端重算。
/// 公式与跳转条件共用 <c>WorkflowCondition</c> 表达式子集，不执行任意脚本。
/// </summary>
public class WorkflowFormFormulaTests
{
    private static string Envelope(string rule) =>
        $"{{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":{rule},\"option\":{{}}}}";

    [Fact]
    public void 公式字段与函数应可保存()
    {
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"inputNumber\",\"field\":\"price\",\"title\":\"单价\"}," +
            "{\"type\":\"inputNumber\",\"field\":\"quantity\",\"title\":\"数量\"}," +
            "{\"type\":\"inputNumber\",\"field\":\"total\",\"title\":\"金额\"," +
            "\"calculate\":{\"expr\":\"round(price * quantity, 2)\"}}," +
            "{\"type\":\"input\",\"field\":\"label\",\"calculate\":{\"expr\":\"concat('金额：', total)\"}}]"));
    }

    [Fact]
    public void 布局容器内字段同层参与公式引用()
    {
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"fcRow\",\"children\":[" +
            "{\"type\":\"col\",\"children\":[{\"type\":\"inputNumber\",\"field\":\"price\"}]}," +
            "{\"type\":\"col\",\"children\":[{\"type\":\"inputNumber\",\"field\":\"total\"," +
            "\"calculate\":{\"expr\":\"price * 2\"}}]}]}]"));
    }

    [Theory]
    [InlineData("\"calculate\":{\"expr\":\"\"}", "不能为空")]
    [InlineData("\"calculate\":{\"expr\":\"price *\"}", "公式表达式非法")]
    [InlineData("\"calculate\":{\"expr\":\"missing + 1\"}", "不存在的字段 missing")]
    [InlineData("\"calculate\":{\"expr\":\"total + 1\"}", "不能引用自身")]
    [InlineData("\"calculate\":{\"expr\":\"price\",\"strict\":\"yes\"}", "strict 必须是布尔值")]
    [InlineData("\"calculate\":{\"expr\":\"price\",\"onChange\":\"x\"}", "未允许的键 onChange")]
    public void 非法公式配置应拒绝(string calculate, string message)
    {
        var error = Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"inputNumber\",\"field\":\"price\"}," +
            $"{{\"type\":\"inputNumber\",\"field\":\"total\",{calculate}}}]")));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void 公式不得跨层引用子表单字段()
    {
        var error = Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"inputNumber\",\"field\":\"total\",\"calculate\":{\"expr\":\"detail + 1\"}}," +
            "{\"type\":\"group\",\"field\":\"meta\",\"props\":{\"rule\":[" +
            "{\"type\":\"inputNumber\",\"field\":\"detail\"}]}}]")));
        Assert.Contains("不存在的字段 detail", error.Message);
    }

    [Fact]
    public void 公式循环引用应拒绝()
    {
        var error = Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"inputNumber\",\"field\":\"a\",\"calculate\":{\"expr\":\"b + 1\"}}," +
            "{\"type\":\"inputNumber\",\"field\":\"b\",\"calculate\":{\"expr\":\"a + 1\"}}]")));
        Assert.Contains("循环引用", error.Message);
    }

    [Fact]
    public void 子表单与附件控件不允许公式()
    {
        var nested = Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"inputNumber\",\"field\":\"amount\",\"calculate\":{\"expr\":\"1 + 1\"}}]}}]")));
        Assert.Contains("子表单不支持", nested.Message);

        var upload = Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"upload\",\"field\":\"files\",\"calculate\":{\"expr\":\"1 + 1\"}}]")));
        Assert.Contains("不支持公式计算", upload.Message);
    }

    [Fact]
    public void 服务端按依赖顺序重算并覆盖提交值()
    {
        const string form = "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
                            "{\"type\":\"inputNumber\",\"field\":\"price\"}," +
                            "{\"type\":\"inputNumber\",\"field\":\"quantity\"}," +
                            "{\"type\":\"inputNumber\",\"field\":\"subtotal\",\"calculate\":{\"expr\":\"price * quantity\"}}," +
                            "{\"type\":\"inputNumber\",\"field\":\"total\",\"calculate\":{\"expr\":\"round(subtotal * 1.1, 2)\"}}]}";
        WorkflowFormRuleValidator.ValidateSchema(form);

        var data = new Dictionary<string, object?>
        {
            ["price"] = 2.5m,
            ["quantity"] = 4,
            ["subtotal"] = 999m,
            ["total"] = 999m
        };
        WorkflowFormRuleValidator.ApplyCalculations(form, data);

        Assert.Equal(10m, data["subtotal"]);
        Assert.Equal(11m, data["total"]);
    }

    [Fact]
    public void 引用字段缺失时清除目标值()
    {
        const string form = "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
                            "{\"type\":\"inputNumber\",\"field\":\"price\"}," +
                            "{\"type\":\"inputNumber\",\"field\":\"quantity\"}," +
                            "{\"type\":\"inputNumber\",\"field\":\"total\",\"calculate\":{\"expr\":\"price * quantity\"}}]}";

        var data = new Dictionary<string, object?> { ["price"] = 2m, ["total"] = 100m };
        WorkflowFormRuleValidator.ApplyCalculations(form, data);

        Assert.False(data.ContainsKey("total"));
    }

    [Fact]
    public void 隐藏字段不参与重算也不会被写回()
    {
        const string form = "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
                            "{\"type\":\"inputNumber\",\"field\":\"price\"}," +
                            "{\"type\":\"inputNumber\",\"field\":\"total\",\"calculate\":{\"expr\":\"price * 2\"}}]}";

        var data = new Dictionary<string, object?> { ["price"] = 3m };
        WorkflowFormRuleValidator.ApplyCalculations(form, data, ["total"]);

        Assert.False(data.ContainsKey("total"));
    }

    [Fact]
    public void 严格模式校验客户端提交值()
    {
        const string form = "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
                            "{\"type\":\"inputNumber\",\"field\":\"price\"}," +
                            "{\"type\":\"inputNumber\",\"field\":\"total\",\"calculate\":{\"expr\":\"price * 2\",\"strict\":true}}]}";

        var matched = new Dictionary<string, object?> { ["price"] = 3m, ["total"] = "6" };
        WorkflowFormRuleValidator.ApplyCalculations(form, matched);
        Assert.Equal(6m, matched["total"]);

        var mismatch = new Dictionary<string, object?> { ["price"] = 3m, ["total"] = 5m };
        var error = Assert.Throws<DomainException>(() =>
            WorkflowFormRuleValidator.ApplyCalculations(form, mismatch));
        Assert.Contains("公式计算结果与提交值不一致", error.Message);
    }
}
