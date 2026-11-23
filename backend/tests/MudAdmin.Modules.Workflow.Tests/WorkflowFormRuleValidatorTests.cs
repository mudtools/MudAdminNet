using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>表单 rule 校验器：包装结构、白名单、体积/深度/节点限制、数据校验与字段权限应用。</summary>
public sealed class WorkflowFormRuleValidatorTests
{
    private const string Wrapped =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\"," +
        "\"rule\":[{\"type\":\"input\",\"field\":\"reason\",\"title\":\"事由\",\"validate\":[{\"required\":true}]}," +
        "{\"type\":\"inputNumber\",\"field\":\"days\",\"title\":\"天数\"}],\"option\":{}}";

    [Fact]
    public void 合法包装_通过且能提取字段()
    {
        WorkflowFormRuleValidator.ValidateSchema(Wrapped);

        var fields = WorkflowFormRuleValidator.ExtractFields(Wrapped);
        Assert.Equal(["reason", "days"], fields.Select(field => field.Field));
        Assert.Equal("事由", fields[0].Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("{\"engine\":\"form-create\",\"rule\":[]}")]
    [InlineData("{\"schemaVersion\":1,\"engine\":\"other\",\"rule\":[]}")]
    [InlineData("{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":{}}")]
    public void 非法包装_被拒绝(string json)
    {
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(json));
    }

    [Fact]
    public void 非白名单控件与危险属性_被拒绝()
    {
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"html\",\"field\":\"x\"}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"x\",\"props\":{\"innerHTML\":\"<script>\"}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"x\",\"onClick\":\"alert(1)\"}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"x\",\"unknownKey\":1}]")));
    }

    [Fact]
    public void 非法字段名与同层重复_被拒绝()
    {
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"1bad\"}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"a\"},{\"type\":\"input\",\"field\":\"a\"}]")));
    }

    [Fact]
    public void 节点数量与体积超限_被拒绝()
    {
        var many = string.Join(',', Enumerable.Range(0, WorkflowFormRuleValidator.MaxNodes + 1)
            .Select(index => $"{{\"type\":\"input\",\"field\":\"f{index}\"}}"));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope($"[{many}]")));

        var huge = new string('x', WorkflowFormRuleValidator.MaxBytes);
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(huge));
    }

    [Fact]
    public void 数据校验_必填与未知字段()
    {
        WorkflowFormRuleValidator.ValidateData(Wrapped, new Dictionary<string, object?>
        {
            ["reason"] = "事假",
            ["days"] = 2
        });

        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["days"] = 2 }));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["reason"] = "事假", ["other"] = 1 }));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = "两天" }));
    }

    [Fact]
    public void 字段权限_hidden剥离_readonly有旧值覆盖_无旧值放行()
    {
        var permissions = new Dictionary<string, string>
        {
            ["secret"] = WorkflowFormFieldPermissionConfig.Hidden,
            ["days"] = WorkflowFormFieldPermissionConfig.Readonly,
            ["reason"] = WorkflowFormFieldPermissionConfig.Readonly
        };
        var previous = new Dictionary<string, object?> { ["days"] = 1 };
        var submitted = new Dictionary<string, object?>
        {
            ["reason"] = "改后",
            ["days"] = 99,
            ["secret"] = "不应落库"
        };

        var result = WorkflowFormRuleValidator.ApplyFieldPermissions(submitted, permissions, previous);
        Assert.False(result.ContainsKey("secret"));
        Assert.Equal(1, result["days"]);
        Assert.Equal("改后", result["reason"]);
    }

    [Fact]
    public void 字段权限_节点必填追加拒绝_隐藏抑制表单必填()
    {
        // reason 在表单内必填；节点 no-required 时不传应报必填
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["days"] = 2 }));

        // 同一字段 hidden 优先：跳过表单自身必填
        WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["days"] = 2 }, ["reason"]);

        // 节点追加必填：days 未传时拒绝
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["reason"] = "事假" }, null, ["days"]));
        WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }, null, ["days"]);
    }

    [Fact]
    public void 字段权限_路径键支持嵌套对象剥离()
    {
        var permissions = new Dictionary<string, string>
        {
            ["sub.amount"] = WorkflowFormFieldPermissionConfig.Hidden
        };
        var submitted = new Dictionary<string, object?>
        {
            ["sub"] = new Dictionary<string, object?> { ["amount"] = 1, ["note"] = "ok" }
        };

        var result = WorkflowFormRuleValidator.ApplyFieldPermissions(submitted, permissions, null);

        var sub = Assert.IsType<Dictionary<string, object?>>(result["sub"]);
        Assert.False(sub.ContainsKey("amount"));
        Assert.Equal("ok", sub["note"]);
        Assert.True(WorkflowFormRuleValidator.TryGetValueByPath(submitted, "sub.note", out var note));
        Assert.Equal("ok", note);
    }

    [Fact]
    public void 字段权限_子表单按行剥离与只读覆盖()
    {
        var submitted = new Dictionary<string, object?>
        {
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["amount"] = 9, ["note"] = "a" },
                new Dictionary<string, object?> { ["amount"] = 8, ["note"] = "b" }
            }
        };
        var permissions = new Dictionary<string, string>
        {
            ["items.amount"] = WorkflowFormFieldPermissionConfig.Readonly,
            ["items.note"] = WorkflowFormFieldPermissionConfig.Hidden
        };
        var previous = new Dictionary<string, object?>
        {
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["amount"] = 1 },
                new Dictionary<string, object?> { ["amount"] = 2 }
            }
        };

        var result = WorkflowFormRuleValidator.ApplyFieldPermissions(submitted, permissions, previous);

        var rows = Assert.IsType<List<object?>>(result["items"]);
        var first = Assert.IsType<Dictionary<string, object?>>(rows[0]);
        var second = Assert.IsType<Dictionary<string, object?>>(rows[1]);
        Assert.Equal(1, first["amount"]);
        Assert.Equal(2, second["amount"]);
        Assert.False(first.ContainsKey("note"));
        Assert.False(second.ContainsKey("note"));
    }

    [Fact]
    public void 节点必填_子表单路径按行检查()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"note\"}]}}]}";

        Dictionary<string, object?> Rows(params object?[] notes) => new()
        {
            ["items"] = notes.Select(note => (object?)new Dictionary<string, object?> { ["note"] = note }).ToList()
        };

        WorkflowFormRuleValidator.ValidateData(form, Rows("a", "b"), null, ["items.note"]);
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            Rows("a", null), null, ["items.note"]));
    }

    [Fact]
    public void 设计器原生键_class与id_放行()
    {
        // 设计器「样式」面板直接产出 class/id（form-create 会渲染为 DOM class/id）
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"reason\",\"class\":\"my-input\",\"id\":\"reason-input\"}]"));
    }

    [Fact]
    public void 引擎内部键_required与effect_仍被拒绝()
    {
        // $required/effect 必须在设计器边界归一化为 validate 规则，存储契约不直接放行引擎键
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"reason\",\"$required\":true}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"reason\",\"effect\":{\"fetch\":\"\"}}]")));
    }

    private static string Envelope(string rule) =>
        $"{{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":{rule},\"option\":{{}}}}";
}
