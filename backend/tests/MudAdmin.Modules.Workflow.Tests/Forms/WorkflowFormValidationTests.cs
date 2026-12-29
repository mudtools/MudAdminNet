using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 字段校验规则：共享清单 validate 段锁定双端词表，
/// 双端用例集（docs/contracts/workflow-form-validation-cases.json）由前后端测试共同消费，
/// 保证 required/pattern/min/max 的保存期白名单与运行期求值口径一致。
/// </summary>
public sealed class WorkflowFormValidationTests
{
    [Fact]
    public void 校验规则词表与共享清单一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var validate = document.RootElement.GetProperty("validate");

        Assert.Equal(ReadStrings(validate, "keys"), WorkflowFormRuleValidator.AllowedValidationKeys.OrderBy(item => item));
        Assert.Equal(ReadStrings(validate, "modes"), WorkflowFormRuleValidator.AllowedValidationModes.OrderBy(item => item));
        Assert.Equal(ReadStrings(validate, "types"), WorkflowFormRuleValidator.AllowedValidationTypes.OrderBy(item => item));
        Assert.Equal(ReadStrings(validate, "triggers"),
            WorkflowFormRuleValidator.AllowedValidationTriggers.OrderBy(item => item));
    }

    [Fact]
    public void 校验规则形状白名单()
    {
        // 归一化后的键写法与设计器 mode 写法都允许保存
        WorkflowFormRuleValidator.ValidateSchema(Envelope(Field("input",
            "[{\"required\":true}," +
            "{\"pattern\":\"^\\\\d+$\",\"min\":1,\"max\":10,\"message\":\"提示\",\"trigger\":[\"blur\",\"change\"],\"type\":\"string\"}," +
            "{\"mode\":\"notRequired\"}]")));

        // 容器/属性/写法非法一律拒绝
        AssertRejected("[{}]");
        AssertRejected("[\"required\"]");
        AssertRejected("[{\"enum\":[\"a\",\"b\"]}]");
        AssertRejected("[{\"mode\":\"email\"}]");
        AssertRejected("[{\"required\":\"yes\"}]");
        AssertRejected("[{\"pattern\":123}]");
        AssertRejected("[{\"pattern\":\"(\"}]");
        AssertRejected("[{\"pattern\":\"" + new string('a', 513) + "\"}]");
        AssertRejected("[{\"min\":5,\"max\":1}]");
        AssertRejected("[{\"min\":\"1\"}]");
        AssertRejected("[{\"trigger\":\"focus\"}]");
        AssertRejected("[{\"type\":\"date\"}]");
        AssertRejected("[{\"message\":\"" + new string('提', 300) + "\"}]");

        // validate 必须是数组
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "{\"type\":\"input\",\"field\":\"sample\",\"validate\":{\"required\":true}}")));
    }

    [Fact]
    public void 设计器必填写法按mode识别()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"input\",\"field\":\"sample\",\"validate\":[{\"mode\":\"required\"}]}]}";

        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?>()));
        WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["sample"] = "已填" });
    }

    [Fact]
    public void 子表行内规则同样生效()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[" +
            "{\"type\":\"inputNumber\",\"field\":\"qty\",\"validate\":[{\"min\":1,\"max\":99}]}]}}]}";

        WorkflowFormRuleValidator.ValidateData(form, new Dictionary<string, object?>
        {
            ["items"] = new List<object?> { new Dictionary<string, object?> { ["qty"] = 2 } }
        });
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?>
            {
                ["items"] = new List<object?> { new Dictionary<string, object?> { ["qty"] = 100 } }
            }));
    }

    [Fact]
    public void 双端共享用例集()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(CasesPath()));
        var cases = document.RootElement.GetProperty("cases").EnumerateArray().ToArray();
        Assert.NotEmpty(cases);

        foreach (var item in cases)
        {
            var name = item.GetProperty("name").GetString();
            var control = item.GetProperty("control").GetString()!;
            var validate = item.GetProperty("validate").GetRawText();
            var value = item.GetProperty("value").Clone();
            var valid = item.GetProperty("valid").GetBoolean();
            var message = item.TryGetProperty("message", out var messageElement)
                ? messageElement.GetString()
                : null;

            var form = Envelope(Field(control, validate));
            var data = new Dictionary<string, object?> { ["sample"] = value };

            if (valid)
            {
                WorkflowFormRuleValidator.ValidateData(form, data);
                continue;
            }

            var error = Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form, data));
            Assert.True(message is null || error.Message.Contains(message, StringComparison.Ordinal),
                $"用例「{name}」错误文案不符：{error.Message}");
        }
    }

    private static void AssertRejected(string validate)
    {
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(Field("input", validate))));
    }

    private static IEnumerable<string> ReadStrings(JsonElement section, string name) =>
        section.GetProperty(name).EnumerateArray()
            .Select(item => item.GetString()!)
            .OrderBy(item => item, StringComparer.Ordinal);

    private static string Field(string type, string validate) =>
        $"{{\"type\":\"{type}\",\"field\":\"sample\",\"validate\":{validate}}}";

    private static string Envelope(string rule) =>
        $"{{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":[{rule}],\"option\":{{}}}}";

    private static string ManifestPath() => ContractPath("workflow-form-controls.json");

    private static string CasesPath() => ContractPath("workflow-form-validation-cases.json");

    private static string ContractPath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "docs", "contracts", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException($"未找到 docs/contracts/{fileName}");
    }
}
