using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;
using System.Text.Json;
using static MudAdmin.Modules.Workflow.Application.Forms.WorkflowFormRuleValidator;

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
    public void 联动目标必须存在且不能自引用()
    {
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"select\",\"field\":\"kind\",\"control\":[{\"value\":1,\"rule\":[\"missing\"]}]}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"select\",\"field\":\"kind\",\"control\":[{\"value\":1,\"rule\":[\"kind\"]}]}]")));
    }

    [Fact]
    public void 联动目标限定同层_布局children共享字段_子表单规则独立()
    {
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"div\",\"children\":[" +
            "{\"type\":\"select\",\"field\":\"kind\",\"control\":[{\"value\":1,\"rule\":[\"desc\"]}]}," +
            "{\"type\":\"input\",\"field\":\"desc\"}]}]"));

        // desc 只在 group 的子规则层，根层 control 不得跨层引用
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"select\",\"field\":\"kind\",\"control\":[{\"value\":1,\"rule\":[\"desc\"]}]}," +
            "{\"type\":\"group\",\"field\":\"meta\",\"props\":{\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"detail\"}]}}]")));
        // 子表单 control 也不得反向引用根层字段
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"root\"}," +
            "{\"type\":\"group\",\"field\":\"meta\",\"props\":{\"rule\":[" +
            "{\"type\":\"select\",\"field\":\"kind\",\"control\":[{\"value\":1,\"rule\":[\"root\"]}]}]}}]")));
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
        WorkflowFormRuleValidator.ValidateData(Form, data, new FormValidationContext(result.Hidden, result.Required));
    }

    [Fact]
    public void 禁用字段无历史值剥离客户端伪造值()
    {
        var data = Data(("kind", "other"), ("other", "说明"), ("note", "伪造"));

        WorkflowFormRuleValidator.ApplyDeclarativeControls(Form, data, null);

        Assert.False(data.ContainsKey("note"));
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
            WorkflowFormRuleValidator.ValidateData(Form, data, new FormValidationContext(result.Hidden, result.Required)));

        data["amount"] = 1L;
        WorkflowFormRuleValidator.ValidateData(Form, data, new FormValidationContext(result.Hidden, result.Required));
    }

    [Fact]
    public void 隐藏优先于必填()
    {
        var data = Data(("kind", "y"), ("desc", "有值"));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(Form, data, null);

        Assert.Contains("desc", result.Hidden);
        Assert.DoesNotContain("desc", result.Required);
        Assert.DoesNotContain("desc", data.Keys);
        WorkflowFormRuleValidator.ValidateData(Form, data, new FormValidationContext(result.Hidden, result.Required));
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

    [Fact]
    public void 链式联动_前级隐藏后再计算后级显隐()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"select\",\"field\":\"mode\",\"control\":[" +
            "{\"condition\":\"!=\",\"value\":\"locked\",\"rule\":[\"middle\"]}]}," +
            "{\"type\":\"input\",\"field\":\"middle\",\"control\":[" +
            "{\"value\":\"show\",\"rule\":[\"tail\"]}]}," +
            "{\"type\":\"input\",\"field\":\"tail\"}]}";
        var data = Data(("mode", "locked"), ("middle", "show"), ("tail", "伪造值"));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(form, data, null);

        Assert.Contains("middle", result.Hidden);
        Assert.Contains("tail", result.Hidden);
        Assert.False(data.ContainsKey("middle"));
        Assert.False(data.ContainsKey("tail"));
    }

    [Fact]
    public void 链式联动_前级禁用归一化后再计算后级显隐()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"select\",\"field\":\"mode\",\"control\":[" +
            "{\"value\":\"locked\",\"rule\":[\"middle\"],\"method\":\"disabled\"}]}," +
            "{\"type\":\"input\",\"field\":\"middle\",\"control\":[" +
            "{\"value\":\"show\",\"rule\":[\"tail\"]}]}," +
            "{\"type\":\"input\",\"field\":\"tail\"}]}";
        var data = Data(("mode", "locked"), ("middle", "hide"), ("tail", "伪造值"));
        var previous = Data(("middle", "show"));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(form, data, previous);

        Assert.Equal("show", data["middle"]);
        Assert.DoesNotContain("tail", result.Hidden);
        Assert.Equal("伪造值", data["tail"]);
    }

    private const string RowForm =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
        "{\"type\":\"select\",\"field\":\"kind\",\"title\":\"根类型\"}," +
        "{\"type\":\"group\",\"field\":\"items\",\"title\":\"明细\",\"props\":{\"rule\":[" +
        "{\"type\":\"select\",\"field\":\"kind\",\"title\":\"行类型\",\"control\":[" +
        "{\"value\":\"plain\",\"rule\":[\"remark\"]}," +
        "{\"value\":\"mustRemark\",\"rule\":[\"remark\"]}," +
        "{\"value\":\"mustRemark\",\"rule\":[\"remark\"],\"method\":\"required\"}," +
        "{\"value\":\"lock\",\"rule\":[\"remark\"]}," +
        "{\"value\":\"lock\",\"rule\":[\"amount\"],\"method\":\"disabled\"}," +
        "{\"value\":\"detail\",\"rule\":[\"memo\"]}]}," +
        "{\"type\":\"input\",\"field\":\"remark\",\"title\":\"行备注\",\"validate\":[{\"required\":true}]}," +
        "{\"type\":\"inputNumber\",\"field\":\"amount\",\"title\":\"金额\"}," +
        "{\"type\":\"input\",\"field\":\"memo\",\"title\":\"行说明\",\"validate\":[{\"required\":true}]}]}}]}";

    private static List<object?> Rows(params Dictionary<string, object?>?[] rows)
        => rows.Select(row => (object?)row).ToList();

    [Fact]
    public void 子表行内显隐与必填按行求值()
    {
        var data = Data(
            ("kind", "plain"),
            ("items", Rows(
                Data(("kind", "plain"), ("remark", "r0")),
                Data(("kind", "mustRemark")))));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(RowForm, data, null);

        var rows = Assert.IsType<List<object?>>(data["items"]);
        Assert.Equal("r0", Assert.IsType<Dictionary<string, object?>>(rows[0])["remark"]);
        // 非 detail 行 memo 被剥离；memo 的静态必填随之跳过
        Assert.Equal(("items.memo", "0"), (result.Rows![0].Path, result.Rows[0].RowPath));
        Assert.Contains(result.Rows, rule => rule is { Path: "items.memo", RowPath: "1", Hidden: true });
        Assert.Contains(result.Rows, rule => rule is { Path: "items.remark", RowPath: "1", Required: true });
        Assert.DoesNotContain(result.Rows, rule => rule.Path == "items.remark" && rule.RowPath == "0"
                                                   && rule.Hidden);

        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(RowForm, data,
            new FormValidationContext(result.Hidden, result.Required, result.Rows)));

        Assert.IsType<Dictionary<string, object?>>(rows[1])["remark"] = "补填";
        WorkflowFormRuleValidator.ValidateData(RowForm, data, new FormValidationContext(result.Hidden, result.Required, result.Rows));
    }

    [Fact]
    public void 子表行内禁用回填同索引历史行值()
    {
        var data = Data(
            ("kind", "plain"),
            ("items", Rows(
                Data(("kind", "plain"), ("remark", "r0"), ("amount", 10L)),
                Data(("kind", "lock"), ("remark", "r1"), ("amount", 999L)),
                Data(("kind", "plain"), ("remark", "r2"), ("amount", 30L)))));
        var previous = Data(
            ("items", Rows(
                Data(("amount", 100L)),
                Data(("amount", 200L)),
                Data(("amount", 300L)))));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(RowForm, data, previous);

        var rows = Assert.IsType<List<object?>>(data["items"]);
        Assert.Equal(10L, Assert.IsType<Dictionary<string, object?>>(rows[0])["amount"]);
        Assert.Equal(200L, Assert.IsType<Dictionary<string, object?>>(rows[1])["amount"]);
        Assert.Equal(30L, Assert.IsType<Dictionary<string, object?>>(rows[2])["amount"]);
        WorkflowFormRuleValidator.ValidateData(RowForm, data, new FormValidationContext(result.Hidden, result.Required, result.Rows));
    }

    [Fact]
    public void 子表历史空行保留索引_禁用值不会回填到错误行()
    {
        var data = Data(("items", Rows(
            Data(("kind", "lock"), ("remark", "r0"), ("amount", 999L)),
            Data(("kind", "lock"), ("remark", "r1"), ("amount", 999L)),
            Data(("kind", "lock"), ("remark", "r2"), ("amount", 999L)))));
        var previous = Data(("items", Rows(
            Data(("amount", 100L)),
            (Dictionary<string, object?>?)null,
            Data(("amount", 300L)))));

        WorkflowFormRuleValidator.ApplyDeclarativeControls(RowForm, data, previous);

        var rows = Assert.IsType<List<object?>>(data["items"]);
        Assert.Equal(100L, Assert.IsType<Dictionary<string, object?>>(rows[0])["amount"]);
        Assert.False(Assert.IsType<Dictionary<string, object?>>(rows[1]).ContainsKey("amount"));
        Assert.Equal(300L, Assert.IsType<Dictionary<string, object?>>(rows[2])["amount"]);
    }

    [Fact]
    public void 子表新增行禁用字段无历史值剥离()
    {
        var data = Data(("kind", "plain"), ("items", Rows(
            Data(("kind", "lock"), ("remark", "r0"), ("amount", 999L)))));

        WorkflowFormRuleValidator.ApplyDeclarativeControls(RowForm, data, null);

        var rows = Assert.IsType<List<object?>>(data["items"]);
        var row = Assert.IsType<Dictionary<string, object?>>(rows[0]);
        Assert.False(row.ContainsKey("amount"));
    }

    [Fact]
    public void 子表行内条件缺省回退根层字段()
    {
        var data = Data(
            ("kind", "detail"),
            ("items", Rows(
                Data(("memo", "m0")),
                Data(("kind", "plain"), ("remark", "r1"), ("memo", "m1")))));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(RowForm, data, null);

        var rows = Assert.IsType<List<object?>>(data["items"]);
        // 首行无 kind：条件读取根层 kind=detail，memo 保留
        Assert.Equal("m0", Assert.IsType<Dictionary<string, object?>>(rows[0])["memo"]);
        // 次行自带 kind=plain：行内值优先，memo 被剥离
        Assert.Null(Assert.IsType<Dictionary<string, object?>>(rows[1]).GetValueOrDefault("memo"));
        Assert.Contains(result.Rows!, rule => rule is { Path: "items.memo", RowPath: "1", Hidden: true });
        WorkflowFormRuleValidator.ValidateData(RowForm, data, new FormValidationContext(result.Hidden, result.Required, result.Rows));
    }

    [Fact]
    public void 子表链式联动_按归一化后的行值迭代()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"select\",\"field\":\"mode\",\"control\":[" +
            "{\"condition\":\"!=\",\"value\":\"locked\",\"rule\":[\"middle\"]}]}," +
            "{\"type\":\"input\",\"field\":\"middle\",\"control\":[" +
            "{\"value\":\"show\",\"rule\":[\"tail\"]}]}," +
            "{\"type\":\"input\",\"field\":\"tail\"}]}}]}";
        var data = Data(("items", Rows(
            Data(("mode", "locked"), ("middle", "show"), ("tail", "伪造值")))));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(form, data, null);

        var row = Assert.IsType<Dictionary<string, object?>>(
            Assert.IsType<List<object?>>(data["items"])[0]);
        Assert.False(row.ContainsKey("middle"));
        Assert.False(row.ContainsKey("tail"));
        Assert.Contains(result.Rows!, rule => rule is { Path: "items.tail", RowPath: "0", Hidden: true });
    }

    [Fact]
    public void 子表链式联动_前级禁用归一化后恢复后级原始值()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"select\",\"field\":\"mode\",\"control\":[" +
            "{\"value\":\"locked\",\"rule\":[\"middle\"],\"method\":\"disabled\"}]}," +
            "{\"type\":\"input\",\"field\":\"middle\",\"control\":[" +
            "{\"value\":\"show\",\"rule\":[\"tail\"]}]}," +
            "{\"type\":\"input\",\"field\":\"tail\"}]}}]}";
        var data = Data(("items", Rows(
            Data(("mode", "locked"), ("middle", "hide"), ("tail", "原始值")))));
        var previous = Data(("items", Rows(Data(("middle", "show")))));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(form, data, previous);

        var row = Assert.IsType<Dictionary<string, object?>>(
            Assert.IsType<List<object?>>(data["items"])[0]);
        Assert.Equal("show", row["middle"]);
        Assert.Equal("原始值", row["tail"]);
        Assert.DoesNotContain(result.Rows!, rule => rule is { Path: "items.tail", Hidden: true });
    }

    private const string NestedRowForm =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
        "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
        "{\"type\":\"input\",\"field\":\"remark\"}," +
        "{\"type\":\"group\",\"field\":\"children\",\"props\":{\"rule\":[" +
        "{\"type\":\"select\",\"field\":\"innerKind\",\"control\":[" +
        "{\"value\":\"show\",\"rule\":[\"innerNote\"]}]}," +
        "{\"type\":\"input\",\"field\":\"innerNote\",\"validate\":[{\"required\":true}]}]}}]}}]}";

    [Fact]
    public void 嵌套子表行内联动按层级行号求值()
    {
        var data = Data(
            ("items", Rows(
                Data(("remark", "r0"), ("children", Rows(
                    Data(("innerKind", "hide"), ("innerNote", "n0")),
                    Data(("innerKind", "show"))))),
                Data(("remark", "r1"), ("children", Rows(
                    Data(("innerKind", "hide"), ("innerNote", "n1"))))))));

        var result = WorkflowFormRuleValidator.ApplyDeclarativeControls(NestedRowForm, data, null);
        var rows = result.Rows;
        Assert.NotNull(rows);

        Assert.Contains(rows, rule => rule is
        {
            Path: "items.children.innerNote", RowPath: "0.0", Hidden: true
        });
        Assert.Contains(rows, rule => rule is
        {
            Path: "items.children.innerNote", RowPath: "1.0", Hidden: true
        });
        Assert.DoesNotContain(rows, rule => rule is
        {
            Path: "items.children.innerNote", RowPath: "0.1"
        });

        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(NestedRowForm, data,
            new FormValidationContext(result.Hidden, result.Required, rows)));

        var outer = Assert.IsType<List<object?>>(data["items"]);
        var secondRow = Assert.IsType<Dictionary<string, object?>>(outer[0]);
        var children = Assert.IsType<List<object?>>(secondRow["children"]);
        Assert.IsType<Dictionary<string, object?>>(children[1])["innerNote"] = "补填";
        WorkflowFormRuleValidator.ValidateData(NestedRowForm, data,
            new FormValidationContext(result.Hidden, result.Required, rows));
    }

    private const string SingleSubForm =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
        "{\"type\":\"subForm\",\"field\":\"meta\",\"props\":{\"rule\":[" +
        "{\"type\":\"select\",\"field\":\"level\",\"control\":[" +
        "{\"value\":\"brief\",\"rule\":[\"detail\"]}]}," +
        "{\"type\":\"input\",\"field\":\"detail\",\"validate\":[{\"required\":true}]}]}}]}";

    [Fact]
    public void 单对象子表单行内联动沿用父级行上下文()
    {
        var brief = Data(("meta", Data(("level", "brief"), ("detail", "有值"))));
        var briefResult = WorkflowFormRuleValidator.ApplyDeclarativeControls(SingleSubForm, brief, null);
        Assert.DoesNotContain(briefResult.Rows ?? [], rule => rule.Hidden);
        WorkflowFormRuleValidator.ValidateData(SingleSubForm, brief,
            new FormValidationContext(briefResult.Hidden, briefResult.Required, briefResult.Rows));

        // 条件不满足：detail 被剥离，静态必填跳过
        var full = Data(("meta", Data(("level", "full"))));
        var fullResult = WorkflowFormRuleValidator.ApplyDeclarativeControls(SingleSubForm, full, null);
        Assert.Contains(fullResult.Rows!, rule => rule is { Path: "meta.detail", RowPath: "", Hidden: true });
        WorkflowFormRuleValidator.ValidateData(SingleSubForm, full,
            new FormValidationContext(fullResult.Hidden, fullResult.Required, fullResult.Rows));

        // 条件满足但缺值：必填拦截
        var missing = Data(("meta", Data(("level", "brief"))));
        var missingResult = WorkflowFormRuleValidator.ApplyDeclarativeControls(SingleSubForm, missing, null);
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(SingleSubForm, missing,
            new FormValidationContext(missingResult.Hidden, missingResult.Required, missingResult.Rows)));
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
