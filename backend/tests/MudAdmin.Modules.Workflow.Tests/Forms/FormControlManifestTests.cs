using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 共享控件清单（docs/contracts/workflow-form-controls.json）锁定服务端白名单：
/// 避免 C#/TS 两份白名单再次手抄漂移（I-05/I-20）。
/// </summary>
public sealed class FormControlManifestTests
{
    private static readonly string[] InvalidCityValues = ["330100", "330200"];
    private static readonly string[] DepartmentIds = ["dept:2", "dept:3"];

    [Fact]
    public void 服务端白名单与清单开放类型一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var openTypes = document.RootElement.GetProperty("controls").EnumerateArray()
            .Where(control => control.GetProperty("open").GetBoolean())
            .SelectMany(control => control.GetProperty("types").EnumerateArray())
            .Select(type => type.GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(openTypes.OrderBy(type => type),
            WorkflowFormRuleValidator.AllowedControlTypes.OrderBy(type => type));
    }

    [Fact]
    public void 清单开放类型的最小规则均可保存()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var openTypes = document.RootElement.GetProperty("controls").EnumerateArray()
            .Where(control => control.GetProperty("open").GetBoolean())
            .SelectMany(control => control.GetProperty("types").EnumerateArray())
            .Select(type => type.GetString()!)
            .Distinct(StringComparer.Ordinal);

        foreach (var type in openTypes)
        {
            // 远程选择必须声明已登记的数据源键；其余类型最小规则只含 type/field
            var props = type == "remoteSelect" ? ",\"props\":{\"sourceKey\":\"demo\"}" : string.Empty;
            WorkflowFormRuleValidator.ValidateSchema(Envelope(
                $"[{{\"type\":\"{type}\",\"field\":\"sampleField\"{props}}}]"));
        }
    }

    [Fact]
    public void 远程选择只接受登记的sourceKey与受控属性()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"remoteSelect\",\"field\":\"city\",\"props\":{\"sourceKey\":\"city-list\",\"placeholder\":\"请选择\"}}]}";

        WorkflowFormRuleValidator.ValidateSchema(form, ["city-list"]);
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(form, ["other"]));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"remoteSelect\",\"field\":\"city\",\"props\":{\"sourceKey\":\"https://evil.example/a\"}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"remoteSelect\",\"field\":\"city\",\"props\":{\"sourceKey\":\"city-list\",\"url\":\"https://evil\"}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"remoteSelect\",\"field\":\"city\"}]")));

        WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["city"] = "330100" });
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["city"] = InvalidCityValues }));
    }

    [Fact]
    public void 脚本类型与未受控上传属性仍被拒绝()
    {
        // 受控附件上传：只保留 multiple/maxCount/accept/disabled/placeholder
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"upload\",\"field\":\"file\",\"props\":{\"multiple\":true,\"maxCount\":5}}]"));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"upload\",\"field\":\"file\",\"props\":{\"action\":\"/upload\"}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"upload\",\"field\":\"file\",\"props\":{\"onSuccess\":\"fn\"}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"upload\",\"field\":\"file\",\"children\":[]}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"html\",\"field\":\"raw\"}]")));
    }

    [Fact]
    public void 附件字段提交必须是引用数组()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"upload\",\"field\":\"files\",\"title\":\"附件\",\"props\":{\"multiple\":true}}]}";

        WorkflowFormRuleValidator.ValidateData(form, new Dictionary<string, object?>
        {
            ["files"] = new List<object?>
            {
                new Dictionary<string, object?> { ["ossId"] = 100L, ["name"] = "合同.pdf", ["url"] = "/a.pdf" }
            }
        });
        // ossId 以数字字符串回填同样合法
        WorkflowFormRuleValidator.ValidateData(form, new Dictionary<string, object?>
        {
            ["files"] = new List<object?> { new Dictionary<string, object?> { ["ossId"] = "100" } }
        });

        // 非数组
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["files"] = "contract.pdf" }));
        // 缺少 ossId
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?>
            {
                ["files"] = new List<object?> { new Dictionary<string, object?> { ["name"] = "合同.pdf" } }
            }));
        // 夹带未允许的键
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?>
            {
                ["files"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["ossId"] = 100L, ["url"] = "/a.pdf", ["extra"] = 1 }
                }
            }));
    }

    [Fact]
    public void 子表单与分组子规则递归校验()
    {
        // 子规则存放在 props.rule（运行时组件契约），允许空子表单
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"inputNumber\",\"field\":\"amount\",\"title\":\"金额\",\"validate\":[{\"required\":true}]}]}}," +
            "{\"type\":\"subForm\",\"field\":\"meta\",\"props\":{\"rule\":[{\"type\":\"input\",\"field\":\"note\"}]}}]"));
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"group\",\"field\":\"items\"}]"));

        // 子规则里的非白名单控件同样被拒绝
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[{\"type\":\"html\",\"field\":\"raw\"}]}}]")));
        // 子规则必须放在 props.rule
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"group\",\"field\":\"items\",\"children\":[]}]")));
        // 非子表单控件不允许在 props 中夹带 rule
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"input\",\"field\":\"reason\",\"props\":{\"rule\":[]}}]")));
        // props.rule 必须是数组
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":{}}}]")));
    }

    [Fact]
    public void 子表单字段路径与同层隔离()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"amount\",\"title\":\"金额\"}]}}," +
            "{\"type\":\"group\",\"field\":\"others\",\"props\":{\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"amount\",\"title\":\"数量\"}]}}]}";

        WorkflowFormRuleValidator.ValidateSchema(form);

        var fields = WorkflowFormRuleValidator.ExtractFields(form);
        Assert.Equal(["items", "items.amount", "others", "others.amount"],
            fields.Select(field => field.Path));

        // 同一子表单内重复字段仍被拒绝
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"amount\"},{\"type\":\"input\",\"field\":\"amount\"}]}}]")));
    }

    [Fact]
    public void 子表单数据按行校验必填类型与未知键()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"inputNumber\",\"field\":\"amount\",\"title\":\"金额\",\"validate\":[{\"required\":true}]}]}}]}";

        WorkflowFormRuleValidator.ValidateData(form, new Dictionary<string, object?>
        {
            ["items"] = new List<object?>
            {
                new Dictionary<string, object?> { ["amount"] = 1 },
                new Dictionary<string, object?> { ["amount"] = 2 }
            }
        });

        // 任一行缺必填
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?>
            {
                ["items"] = new List<object?> { new Dictionary<string, object?> { ["amount"] = 1 }, new Dictionary<string, object?>() }
            }));
        // 行内未知键
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?>
            {
                ["items"] = new List<object?> { new Dictionary<string, object?> { ["amount"] = 1, ["other"] = 2 } }
            }));
        // 行内类型不匹配
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?>
            {
                ["items"] = new List<object?> { new Dictionary<string, object?> { ["amount"] = "很多" } }
            }));
        // 子表单本身必须是数组
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["items"] = "not-array" }));
    }

    [Fact]
    public void 展示型控件允许纯文本子节点()
    {
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"aDivider\",\"children\":[\"分割线\"]}]"));
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"div\",\"native\":true,\"wrap\":{\"show\":false},\"children\":[\"文字\"]}]"));
    }

    [Fact]
    public void 日期时间提交必须为字符串()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"datePicker\",\"field\":\"day\",\"props\":{\"valueFormat\":\"YYYY-MM-DD\"}}]}";

        WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["day"] = "2026-11-23" });
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["day"] = 20261123 }));
    }

    [Fact]
    public void 人员部门字典控件提交字符串或数组()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"userSelect\",\"field\":\"owner\",\"props\":{\"handlerType\":\"用户\"}}," +
            "{\"type\":\"deptSelect\",\"field\":\"org\",\"props\":{\"handlerType\":\"部门\",\"multiple\":true}}," +
            "{\"type\":\"dictSelect\",\"field\":\"status\",\"props\":{\"dictType\":\"sys_normal_disable\"}}]}";

        WorkflowFormRuleValidator.ValidateData(form, new Dictionary<string, object?>
        {
            ["owner"] = "100",
            ["org"] = DepartmentIds,
            ["status"] = "0"
        });

        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["unknown"] = "x" }));
    }

    [Fact]
    public void 金额控件提交必须是数字()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"inputNumber\",\"field\":\"total\",\"props\":{\"precision\":2,\"prefix\":\"¥\"}}]}";

        WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["total"] = 12.5m });
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["total"] = "很多" }));
    }

    [Fact]
    public void 公式词表与清单一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var calculate = document.RootElement.GetProperty("calculate");

        var keys = calculate.GetProperty("keys").EnumerateArray()
            .Select(item => item.GetString()!)
            .OrderBy(item => item);
        var functions = calculate.GetProperty("functions").EnumerateArray()
            .Select(item => item.GetString()!)
            .OrderBy(item => item);

        Assert.Equal(keys, WorkflowFormRuleValidator.AllowedCalculationKeys.OrderBy(item => item));
        Assert.Equal(functions, WorkflowFormRuleValidator.AllowedFormulaFunctions.OrderBy(item => item));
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
