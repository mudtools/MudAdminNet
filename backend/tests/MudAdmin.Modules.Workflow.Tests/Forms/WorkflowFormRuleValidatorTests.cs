using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;
using System.Text.Json;
using static MudAdmin.Modules.Workflow.Application.Forms.WorkflowFormRuleValidator;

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
    public void 原始表单JSON超过1MB_运行时拒绝()
    {
        var huge = new string(' ', WorkflowFormRuleValidator.MaxRuntimeJsonBytes + 1);

        var error = Assert.Throws<DomainException>(() =>
            WorkflowFormRuleValidator.ValidateData(huge, new Dictionary<string, object?>()));
        Assert.Contains("1MB", error.Message);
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
    public void 字段权限_hidden剥离_readonly有旧值覆盖_无旧值剥离()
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
        Assert.False(result.ContainsKey("reason"));
    }

    [Fact]
    public void 字段权限_节点必填追加拒绝_隐藏抑制表单必填()
    {
        // reason 在表单内必填；节点 no-required 时不传应报必填
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["days"] = 2 }));

        // 同一字段 hidden 优先：跳过表单自身必填
        WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["days"] = 2 },
            new FormValidationContext(HiddenFields: ["reason"]));

        // 节点追加必填：days 未传时拒绝
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["reason"] = "事假" },
            new FormValidationContext(RequiredFields: ["days"])));
        WorkflowFormRuleValidator.ValidateData(Wrapped,
            new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 },
            new FormValidationContext(RequiredFields: ["days"]));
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

        // 新增行没有对应历史行，只读/隐藏字段同样必须剥离伪造值
        var withNewRow = new Dictionary<string, object?>
        {
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["amount"] = 9, ["note"] = "伪造" }
            }
        };
        var newResult = WorkflowFormRuleValidator.ApplyFieldPermissions(withNewRow, permissions,
            new Dictionary<string, object?>());
        var newRows = Assert.IsType<List<object?>>(newResult["items"]);
        var newRow = Assert.IsType<Dictionary<string, object?>>(newRows[0]);
        Assert.False(newRow.ContainsKey("amount"));
        Assert.False(newRow.ContainsKey("note"));
    }

    [Fact]
    public void 字段权限_JsonElement子表按行剥离与只读覆盖()
    {
        using var submitted = JsonDocument.Parse(
            """{"items":[{"amount":99,"note":"a"},{"amount":88,"note":"b"}]}""");
        using var previous = JsonDocument.Parse("""{"items":[{"amount":1},{"amount":2}]}""");
        var permissions = new Dictionary<string, string>
        {
            ["items.amount"] = WorkflowFormFieldPermissionConfig.Readonly,
            ["items.note"] = WorkflowFormFieldPermissionConfig.Hidden
        };

        var result = WorkflowFormRuleValidator.ApplyFieldPermissions(
            WorkflowFormRuleValidator.ToDataDictionary(submitted.RootElement), permissions,
            WorkflowFormRuleValidator.ToDataDictionary(previous.RootElement));

        var rows = Assert.IsType<List<object?>>(result["items"]);
        var first = Assert.IsType<Dictionary<string, object?>>(rows[0]);
        var second = Assert.IsType<Dictionary<string, object?>>(rows[1]);
        Assert.Equal(1L, first["amount"]);
        Assert.Equal(2L, second["amount"]);
        Assert.False(first.ContainsKey("note"));
        Assert.False(second.ContainsKey("note"));
    }

    [Fact]
    public void 字段权限_只读父容器缺失时仅回填只读字段()
    {
        var permissions = new Dictionary<string, string>
        {
            ["meta.amount"] = WorkflowFormFieldPermissionConfig.Readonly,
            ["items.amount"] = WorkflowFormFieldPermissionConfig.Readonly
        };
        var previous = new Dictionary<string, object?>
        {
            ["meta"] = new Dictionary<string, object?> { ["amount"] = 1, ["note"] = "历史可写值" },
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["amount"] = 2, ["note"] = "历史行备注" },
                new Dictionary<string, object?> { ["amount"] = 3, ["note"] = "第二行备注" }
            }
        };

        var result = WorkflowFormRuleValidator.ApplyFieldPermissions(null, permissions, previous);

        var meta = Assert.IsType<Dictionary<string, object?>>(result["meta"]);
        Assert.Equal(1, meta["amount"]);
        Assert.False(meta.ContainsKey("note"));
        var rows = Assert.IsType<List<object?>>(result["items"]);
        var first = Assert.IsType<Dictionary<string, object?>>(rows[0]);
        var second = Assert.IsType<Dictionary<string, object?>>(rows[1]);
        Assert.Equal(2, first["amount"]);
        Assert.Equal(3, second["amount"]);
        Assert.False(first.ContainsKey("note"));
        Assert.False(second.ContainsKey("note"));
    }

    [Fact]
    public void 字段权限_隐藏父级不会被后代只读回填重新引入()
    {
        var permissions = new Dictionary<string, string>
        {
            ["meta.amount"] = WorkflowFormFieldPermissionConfig.Readonly,
            ["meta"] = WorkflowFormFieldPermissionConfig.Hidden
        };
        var previous = new Dictionary<string, object?>
        {
            ["meta"] = new Dictionary<string, object?> { ["amount"] = 1 }
        };

        var result = WorkflowFormRuleValidator.ApplyFieldPermissions(null, permissions, previous);

        Assert.False(result.ContainsKey("meta"));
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

        WorkflowFormRuleValidator.ValidateData(form, Rows("a", "b"),
            new FormValidationContext(RequiredFields: ["items.note"]));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            Rows("a", null), new FormValidationContext(RequiredFields: ["items.note"])));
    }

    [Fact]
    public void 子表零行时跳过行内必填_但子表自身必填仍拒绝()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"note\",\"validate\":[{\"required\":true}]}]}}]}";
        var data = new Dictionary<string, object?> { ["items"] = new List<object?>() };

        WorkflowFormRuleValidator.ValidateData(form, data,
            new FormValidationContext(RequiredFields: ["items.note"]));

        const string requiredGroupForm =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"validate\":[{\"required\":true}],\"props\":{\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"note\",\"validate\":[{\"required\":true}]}]}}]}";
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(requiredGroupForm, data));
    }

    [Fact]
    public void 必填_真实JSON空数组仍视为空()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"validate\":[{\"required\":true}],\"props\":{\"rule\":[]}}," +
            "{\"type\":\"upload\",\"field\":\"attachments\",\"validate\":[{\"required\":true}]}]}";
        using var document = JsonDocument.Parse("{\"items\":[],\"attachments\":[]}");
        var data = document.RootElement.EnumerateObject()
            .ToDictionary(property => property.Name, property => (object?)property.Value.Clone());

        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form, data));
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
