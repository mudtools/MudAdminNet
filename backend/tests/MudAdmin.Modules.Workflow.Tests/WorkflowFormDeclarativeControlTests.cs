using System.Text.Json;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 声明式联动（rule.control）：
/// 形状白名单与共享清单一致；服务端兜底显隐/required/disabled，hidden 优先于 required。
/// </summary>
public sealed class WorkflowFormDeclarativeControlTests
{
    private const string Form =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
        "{\"type\":\"select\",\"field\":\"kind\",\"title\":\"类型\",\"control\":[" +
        "{\"value\":\"other\",\"rule\":[\"other\"]}," +
        "{\"value\":\"other\",\"rule\":[\"amount\"],\"method\":\"required\"}," +
        "{\"value\":\"other\",\"rule\":[\"note\"],\"method\":\"disabled\"}," +
        "{\"value\":\"hidden\",\"rule\":[\"secret\"],\"method\":\"display\"}," +
        "{\"value\":\"x\",\"rule\":[\"desc\"]}," +
        "{\"value\":\"y\",\"rule\":[\"desc\"],\"method\":\"required\"}]}," +
        "{\"type\":\"input\",\"field\":\"other\",\"title\":\"说明\"}," +
        "{\"type\":\"inputNumber\",\"field\":\"amount\",\"title\":\"金额\"}," +
        "{\"type\":\"input\",\"field\":\"note\",\"title\":\"备注\"}," +
        "{\"type\":\"input\",\"field\":\"secret\",\"title\":\"密级说明\"}," +
        "{\"type\":\"input\",\"field\":\"desc\",\"title\":\"补充\"}]}";

    private static Dictionary<string, object?> Data(params (string Key, object? Value)[] pairs)
    {
        var data = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in pairs)
        {
            data[key] = value;
        }
        return data;
    }

    [Fact]
    public void 联动词表与共享清单一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var control = document.RootElement.GetProperty("control");
        var methods = control.GetProperty("methods").EnumerateArray()
            .Select(item => item.GetString()!).OrderBy(item => item, StringComparer.Ordinal);
        var conditions = control.GetProperty("conditions").EnumerateArray()
            .Select(item => item.GetString()!).OrderBy(item => item, StringComparer.Ordinal);

        Assert.Equal(methods, WorkflowFormRuleValidator.DeclarativeControlMethods.OrderBy(item => item));
        Assert.Equal(conditions, WorkflowFormRuleValidator.DeclarativeControlConditions.OrderBy(item => item));
    }

    [Fact]
    public void 声明式联动形状白名单()
    {
        WorkflowFormRuleValidator.ValidateSchema(Form);
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"kind\"," +
            "\"control\":[{\"value\":[\"a\",\"b\"],\"condition\":\"in\",\"rule\":[\"desc\"],\"method\":\"required\"}]}," +
            "{\"type\":\"input\",\"field\":\"desc\"}]"));

        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"kind\",\"control\":{}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"kind\",\"control\":[\"desc\"]}]")));
        // handle 等运行期回调与未知键
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"kind\",\"control\":[{\"rule\":[\"desc\"],\"handle\":\"fn\"}]}]")));
        // 目标字段必须是非空字段名数组
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"kind\",\"control\":[{\"value\":1,\"rule\":[]}]}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"kind\",\"control\":[{\"value\":1,\"rule\":[\"1bad\"]}]}]")));
        // method/condition 词表外一律拒绝
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"kind\",\"control\":[{\"value\":1,\"rule\":[\"desc\"],\"method\":\"onChange\"}]}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"kind\",\"control\":[{\"value\":1,\"condition\":\"pattern\",\"rule\":[\"desc\"]}]}]")));
    }

    [Fact]
    public void 条件不满足剥离显隐字段且保持禁用字段原值()
    {
        var data = Data(("kind", "leave"), ("other", "说明"), ("amount", 5L), ("note", "new"), ("secret", "s"));
        var previous = Data(("note", "old"));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(Form, data, previous);

        Assert.Contains("other", result.Hidden);
        Assert.Contains("secret", result.Hidden); // display 条目条件不满足同样隐藏
        Assert.DoesNotContain("other", data.Keys);
        Assert.DoesNotContain("secret", data.Keys);
        Assert.Empty(result.Required);
        // disabled 条目未匹配：不回填历史值
        Assert.Equal("new", data["note"]);
        WorkflowFormRuleValidator.ValidateData(Form, data, result.Hidden, result.Required);
    }

    [Fact]
    public void 条件匹配追加必填并回填禁用历史值()
    {
        var data = Data(("kind", "other"), ("other", "说明"), ("note", "new"));
        var previous = Data(("note", "old"));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(Form, data, previous);

        Assert.DoesNotContain("other", result.Hidden);
        Assert.Contains("amount", result.Required);
        Assert.Equal("old", data["note"]);
        Assert.Throws<DomainException>(() =>
            WorkflowFormRuleValidator.ValidateData(Form, data, result.Hidden, result.Required));

        data["amount"] = 1L;
        WorkflowFormRuleValidator.ValidateData(Form, data, result.Hidden, result.Required);
    }

    [Fact]
    public void 隐藏优先于必填()
    {
        var data = Data(("kind", "y"), ("desc", "有值"));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(Form, data, null);

        Assert.Contains("desc", result.Hidden);
        Assert.DoesNotContain("desc", result.Required);
        Assert.DoesNotContain("desc", data.Keys);
        WorkflowFormRuleValidator.ValidateData(Form, data, result.Hidden, result.Required);
    }

    [Fact]
    public void in条件按数组匹配()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"mode\",\"control\":[" +
            "{\"value\":[\"a\",\"b\"],\"condition\":\"in\",\"rule\":[\"desc\"],\"method\":\"required\"}]}," +
            "{\"type\":\"input\",\"field\":\"desc\"}]}";

        var matched = WorkflowFormRuleValidator.ApplyDeclarativeControls(form, Data(("mode", "a")), null);
        Assert.Contains("desc", matched.Required);

        var missed = WorkflowFormRuleValidator.ApplyDeclarativeControls(form, Data(("mode", "c")), null);
        Assert.Empty(missed.Required);
    }

    private static string Envelope(string rule) =>
        $"{{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":{rule},\"option\":{{}}}}";

    private static string ManifestPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "docs", "contracts", "workflow-form-controls.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("未找到 docs/contracts/workflow-form-controls.json");
    }
}
