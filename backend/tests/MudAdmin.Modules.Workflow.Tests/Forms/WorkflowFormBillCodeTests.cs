using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.SharedKernel.Exceptions;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 在线表单单据编号控件（billCode）：
/// 属性白名单与共享清单一致；草稿可空规则、发布必须可用；子表单/子节点拒绝；
/// 发起取号覆盖客户端值、隐藏字段不取号、办理沿用历史值。
/// </summary>
public sealed class WorkflowFormBillCodeTests
{
    private const string Form =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
        "{\"type\":\"billCode\",\"field\":\"applyNo\",\"title\":\"申请单号\"," +
        "\"props\":{\"ruleCode\":\"LEAVE_APPLY\",\"placeholder\":\"提交后自动生成\"}}," +
        "{\"type\":\"input\",\"field\":\"deptCode\",\"title\":\"部门\"}]}";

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

    [Fact]
    public void 属性白名单与共享清单一致且草稿允许空规则()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var keys = document.RootElement.GetProperty("billCode").GetProperty("keys").EnumerateArray()
            .Select(item => item.GetString()!).OrderBy(item => item, StringComparer.Ordinal).ToArray();
        Assert.Equal(keys, WorkflowFormRuleValidator.AllowedBillCodePropKeys.OrderBy(item => item));

        WorkflowFormRuleValidator.ValidateSchema(Envelope("[{\"type\":\"billCode\",\"field\":\"applyNo\"}]"));
        WorkflowFormRuleValidator.ValidateSchema(Form);

        var fields = WorkflowFormRuleValidator.ExtractFields(Form);
        Assert.True(fields.Single(field => field.Field == "applyNo").ServerOwned);
        Assert.False(fields.Single(field => field.Field == "deptCode").ServerOwned);

        var billCode = Assert.Single(WorkflowFormRuleValidator.ExtractBillCodeFields(Form));
        Assert.Equal("applyNo", billCode.Field);
        Assert.Equal("LEAVE_APPLY", billCode.RuleCode);

        // 子节点、子表单内、未知属性、非法规则编码、非法类型均拒绝
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"billCode\",\"field\":\"applyNo\",\"children\":[\"文本\"]}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"group\",\"field\":\"items\",\"props\":{\"rule\":[{\"type\":\"billCode\",\"field\":\"no\"}]}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"billCode\",\"field\":\"applyNo\",\"props\":{\"action\":\"/take\"}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"billCode\",\"field\":\"applyNo\",\"props\":{\"ruleCode\":\"1 bad\"}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"billCode\",\"field\":\"applyNo\",\"props\":{\"disabled\":\"yes\"}}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"billCode\",\"props\":{\"ruleCode\":\"LEAVE_APPLY\"}}]")));
    }

    [Fact]
    public void 数据校验跳过服务端托管字段的必填与格式规则()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"billCode\",\"field\":\"applyNo\",\"title\":\"申请单号\",\"props\":{\"ruleCode\":\"LEAVE_APPLY\"}," +
            "\"validate\":[{\"required\":true},{\"pattern\":\"^X\"}]}]}";

        // 取号前缺值不按必填拦截（取号流程会填充）
        WorkflowFormRuleValidator.ValidateData(form, new Dictionary<string, object?>());
        // 服务端生成的编号不套用设计器格式规则
        WorkflowFormRuleValidator.ValidateData(form, new Dictionary<string, object?> { ["applyNo"] = "QJ-20261124-0001" });
    }

    [Fact]
    public async Task 发起取号覆盖客户端值且隐藏字段不取号()
    {
        var generator = new FakeGenerator();
        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["applyNo"] = "伪造单号",
            ["deptCode"] = "RD"
        };

        var result = await WorkflowFormBillCodes.IssueAsync(Form, data, [], generator, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("NO-0001", result["applyNo"]);
        var request = Assert.Single(generator.Requests);
        Assert.Equal("LEAVE_APPLY", request.RuleCode);
        Assert.Equal("RD", request.Variables!["deptCode"]);
        Assert.False(request.Variables.ContainsKey("applyNo"));

        var issued = generator.Requests.Count;
        var hidden = await WorkflowFormBillCodes.IssueAsync(Form, new Dictionary<string, object?>(), ["applyNo"],
            generator, CancellationToken.None);
        Assert.Equal(issued, generator.Requests.Count);
        Assert.False(hidden!.ContainsKey("applyNo"));    }

    [Fact]
    public async Task 办理沿用历史单号并补生成缺失值()
    {
        var generator = new FakeGenerator();
        var previous = new Dictionary<string, object?> { ["applyNo"] = "QJ-20261124-0001" };
        var data = new Dictionary<string, object?> { ["applyNo"] = "改号尝试" };

        var preserved = await WorkflowFormBillCodes.PreserveAsync(Form, data, [], previous, generator,
            NullLogger.Instance, CancellationToken.None);
        Assert.Equal("QJ-20261124-0001", preserved!["applyNo"]);
        Assert.Empty(generator.Requests);

        var regenerated = await WorkflowFormBillCodes.PreserveAsync(Form, data, [],
            new Dictionary<string, object?>(), generator, NullLogger.Instance, CancellationToken.None);
        Assert.Equal("NO-0001", regenerated!["applyNo"]);
        Assert.Single(generator.Requests);
    }

    [Fact]
    public async Task 发布前校验规则可用性()
    {
        var generator = new FakeGenerator();
        await WorkflowFormBillCodes.EnsurePublishableAsync(Form, generator, CancellationToken.None);
        Assert.Equal(["LEAVE_APPLY"], generator.Ensured);

        await Assert.ThrowsAsync<DomainException>(() => WorkflowFormBillCodes.EnsurePublishableAsync(
            Envelope("[{\"type\":\"billCode\",\"field\":\"applyNo\"}]"), generator, CancellationToken.None));

        var disabled = new FakeGenerator { EnsureError = new ServiceException("单据规则[请假单]已停用") };
        var error = await Assert.ThrowsAsync<ServiceException>(() => WorkflowFormBillCodes.EnsurePublishableAsync(
            Form, disabled, CancellationToken.None));
        Assert.Contains("applyNo", error.Message);
        Assert.Contains("已停用", error.Message);

        var broken = new FakeGenerator { EnsureError = new DomainException("模板缺少流水段") };
        var domainError = await Assert.ThrowsAsync<DomainException>(() => WorkflowFormBillCodes.EnsurePublishableAsync(
            Form, broken, CancellationToken.None));
        Assert.Contains("applyNo", domainError.Message);
        Assert.Contains("模板缺少流水段", domainError.Message);
    }

    private sealed class FakeGenerator : IBillCodeGenerator
    {
        public List<BillCodeRequest> Requests { get; } = [];
        public List<string> Ensured { get; } = [];
        public Exception? EnsureError { get; init; }

        public Task<BillCodeResult> NextAsync(BillCodeRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            var serial = Requests.Count;
            return Task.FromResult(new BillCodeResult($"NO-{serial:0000}", request.RuleCode, "20261124", serial,
                DateTimeOffset.UnixEpoch));
        }

        public Task<BillCodePreview> PreviewAsync(string ruleCode,
            IReadOnlyDictionary<string, string?>? variables = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task EnsureUsableAsync(string ruleCode, CancellationToken ct = default)
        {
            if (EnsureError is not null)
            {
                throw EnsureError;
            }
            Ensured.Add(ruleCode);
            return Task.CompletedTask;
        }
    }
}
