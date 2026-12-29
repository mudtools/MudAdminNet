using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Conditions;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Install;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>保存/发布共用语义门禁的负向回归，所有用例均走真实命令 Handler。</summary>
public sealed class WorkflowReleaseValidationTests
{
    private const long FormId = 7001;
    private const long DefinitionId = 8001;

    private static readonly string[] DemoSeedFieldNames =
        ["leaveType", "startDate", "endDate", "leaveDays", "remark"];
    private const string Schema = """
        {
          "schemaVersion": 1,
          "engine": "form-create",
          "rule": [
            { "type": "inputNumber", "field": "amount", "title": "金额" },
            { "type": "radio", "field": "leaveType", "title": "请假类型", "options": [
              { "label": "年假", "value": "annual" },
              { "label": "事假", "value": "personal", "disabled": true }
            ] },
            { "type": "remoteSelect", "field": "sourceDept", "title": "来源部门",
              "props": { "sourceKey": "department-options" } },
            { "type": "userSelect", "field": "approver", "title": "审批人",
              "props": { "multiple": true } },
            { "type": "deptSelect", "field": "targetDept", "title": "目标部门" },
            { "type": "billCode", "field": "billCode", "title": "单据编号" }
          ]
        }
        """;

    [Theory]
    [InlineData("eq@@formData.missing|x", null, "未在绑定表单")]
    [InlineData("eq@@formData.Amount|1", null, "未在绑定表单")]
    [InlineData("eq@@formData.amount|abc", null, "右值类型")]
    [InlineData("spel@@formData.amount == 'abc'", null, "值类型")]
    [InlineData("spel@@@demo.check() == 1", null, "无法静态校验")]
    [InlineData("formData.amount >", null, "条件校验失败")]
    [InlineData("like@@formData.amount|1", null, "不支持运算符")]
    [InlineData("eq@@formData.leaveType|personal", null, "不在允许选项")]
    [InlineData("eq@@formData.sourceDept|dept-1", null, "未在服务端登记")]
    [InlineData("spel@@formData.amount >", null, "条件校验失败")]
    [InlineData("snel@@formData.amount >", null, "条件校验失败")]
    [InlineData("default@@formData.amount >", null, "条件校验失败")]
    [InlineData("spel@@unknownField == 1", null, "未在绑定表单")]
    [InlineData(null, "{\"Amount\":\"editable\"}", "不存在")]
    [InlineData(null, "{\"billCode\":\"editable\"}", "不支持字段权限")]
    public async Task 保存与发布_应阻断非法分支条件和字段权限(string? condition, string? permission, string error)
    {
        await AssertBlockedAsync(condition, permission, error);
    }

    [Fact]
    public async Task 规则集条件_同样经过字段语义校验()
    {
        var fixture = CreateFixture();
        var rules = "[{\"when\":\"eq@@formData.missing|x\",\"target\":\"other\",\"then\":[]},"
                    + "{\"when\":\"\",\"target\":\"end\",\"then\":[]}]";
        fixture.Apply.Ext = "[{\"code\":\"NodeKindEnum\",\"value\":\"decision\"},"
                            + $"{{\"code\":\"DecisionEnum\",\"value\":{System.Text.Json.JsonSerializer.Serialize(rules)}}}]";

        var issues = await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips);

        Assert.Contains(issues, issue => issue.Message.Contains("未在绑定表单", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 业务表单_缺少描述符时必须明确拒绝()
    {
        var fixture = CreateFixture();
        fixture.Apply.FormBinding = WorkflowFormBinding.Business("/business/demo")
            .ToStorageJson();
        fixture.ApplyToEnd.SkipCondition = "eq@@formData.amount|1";

        var issues = await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips);

        Assert.Contains(issues, issue => issue.Message.Contains("业务表单描述符非法", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 业务表单_描述符声明的字段可参与条件校验()
    {
        var fixture = CreateFixture();
        fixture.Apply.FormBinding = WorkflowFormBinding.Business("/business/demo")
            .ToStorageJson();
        WorkflowBusinessFormDescriptorValidator.Apply(fixture.Apply, BusinessDescriptor(), "/business/demo");
        fixture.ApplyToEnd.SkipCondition = "eq@@formData.amount|1";
        Assert.Empty(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips));

        fixture.ApplyToEnd.SkipCondition = "eq@@formData.missing|1";
        Assert.Contains(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips),
            issue => issue.Message.Contains("未在绑定表单", StringComparison.Ordinal));
    }

    [Fact]
    public void 业务表单_输入态不含route时Apply注入绑定路由()
    {
        var fixture = CreateFixture();
        fixture.Apply.FormBinding = WorkflowFormBinding.Business("/business/demo")
            .ToStorageJson();

        WorkflowBusinessFormDescriptorValidator.Apply(fixture.Apply, BusinessDescriptor(), "/business/demo");

        using var snapshot = JsonDocument.Parse(
            WorkflowBusinessFormDescriptorValidator.Read(fixture.Apply)!);
        Assert.Equal("/business/demo", snapshot.RootElement.GetProperty("route").GetString());
        var fields = snapshot.RootElement.GetProperty("fields");
        Assert.Equal(1, fields.GetArrayLength());
        Assert.Equal("amount", fields[0].GetProperty("field").GetString());
    }

    [Fact]
    public void 业务表单_输入态携带route或存储态缺route均被拒绝()
    {
        var fixture = CreateFixture();
        var withRoute = JsonSerializer.Deserialize<JsonElement>(
            "{\"schemaVersion\":\"1\",\"engine\":\"business-descriptor\","
            + "\"route\":\"/business/demo\",\"fields\":"
            + JsonSerializer.Serialize(BusinessDescriptor().GetProperty("fields")) + "}");
        var error = Assert.Throws<DomainException>(() =>
            WorkflowBusinessFormDescriptorValidator.Apply(fixture.Apply, withRoute, "/business/demo"));
        Assert.Contains("route", error.Message, StringComparison.Ordinal);

        var storedError = Assert.Throws<DomainException>(() =>
            WorkflowBusinessFormDescriptorValidator.ValidateStored(
                JsonSerializer.Serialize(BusinessDescriptor()), "/business/demo"));
        Assert.Contains("route", storedError.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 演示种子字段集与前端示例对齐()
    {
        using var ext = JsonDocument.Parse(WorkflowDemoFormDescriptor.ApplyFormExt);
        var value = ext.RootElement[0].GetProperty("value").GetString();
        using var descriptor = JsonDocument.Parse(value!);
        var names = descriptor.RootElement.GetProperty("fields").EnumerateArray()
            .Select(field => field.GetProperty("field").GetString())
            .ToArray();
        Assert.Equal(DemoSeedFieldNames, names);
        Assert.Equal("/workflow/leave/start",
            descriptor.RootElement.GetProperty("route").GetString());
    }

    [Fact]
    public void 业务表单_schemaVersion数字形态可落库并规范化为字符串()
    {
        var fixture = CreateFixture();
        var numeric = JsonSerializer.Deserialize<JsonElement>(
            "{\"schemaVersion\":1,\"engine\":\"business-descriptor\",\"fields\":"
            + JsonSerializer.Serialize(BusinessDescriptor().GetProperty("fields")) + "}");
        WorkflowBusinessFormDescriptorValidator.Apply(fixture.Apply, numeric, "/business/demo");

        using var snapshot = JsonDocument.Parse(
            WorkflowBusinessFormDescriptorValidator.Read(fixture.Apply)!);
        Assert.Equal("1", snapshot.RootElement.GetProperty("schemaVersion").GetString());
        Assert.Equal("/business/demo", snapshot.RootElement.GetProperty("route").GetString());
    }

    [Theory]
    [InlineData("2")]
    [InlineData("\"2\"")]
    public void 业务表单_schemaVersion非1一律拒绝(string versionLiteral)
    {
        var fixture = CreateFixture();
        var json = "{\"schemaVersion\":" + versionLiteral
                   + ",\"engine\":\"business-descriptor\",\"fields\":"
                   + JsonSerializer.Serialize(BusinessDescriptor().GetProperty("fields")) + "}";
        var element = JsonSerializer.Deserialize<JsonElement>(json);

        var error = Assert.Throws<DomainException>(() =>
            WorkflowBusinessFormDescriptorValidator.Apply(fixture.Apply, element, "/business/demo"));

        Assert.Contains("schemaVersion", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 业务表单_缺描述符时保存与发布均明确拒绝()
    {
        var save = CreateFixture();
        var saveHandler = new SaveDesignerDefinitionCommandHandler(save.Repository, save.Semantic,
            new WorkflowSubProcessGraphValidator(save.Repository),
            new WorkflowDesignerFormService(save.Forms, []), Substitute.For<ICurrentUser>(), TimeProvider.System);
        var saveError = await Assert.ThrowsAsync<DomainException>(() =>
            saveHandler.Handle(new SaveDesignerDefinitionCommand(new DesignerSaveBo
            {
                ExpectedRevision = "0",
                Definition = ToJson(save.Nodes, save.Skips),
                Form = new DesignerSaveFormBo { Mode = "business", Route = "/business/demo" }
            }), CancellationToken.None).AsTask());
        Assert.Contains("必须提供字段描述符", saveError.Message, StringComparison.Ordinal);
        await save.Repository.DidNotReceive().AddAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
        await save.Repository.DidNotReceive().AddNodesAsync(Arg.Any<IReadOnlyList<FlowNode>>(), Arg.Any<CancellationToken>());

        var publish = CreateFixture();
        publish.Apply.FormBinding = WorkflowFormBinding.Business("/business/demo").ToStorageJson();
        var timer = new WorkflowTimerStartService(Substitute.For<IFlowEngineRepository>(), TimeProvider.System,
            Options.Create(new DisplayOptions()), NullLogger<WorkflowTimerStartService>.Instance);
        var publishHandler = new PublishFlowDefinitionCommandHandler(publish.Repository, publish.Semantic,
            publish.Forms, new WorkflowFormPublishService(publish.Forms, TimeProvider.System,
                [], Substitute.For<IBillCodeGenerator>()), Substitute.For<ICurrentUser>(), timer);
        var publishError = await Assert.ThrowsAsync<DomainException>(() =>
            publishHandler.Handle(new PublishFlowDefinitionCommand(DefinitionId,
                new PublishFlowDefinitionBo { ExpectedRevision = "0" }), CancellationToken.None).AsTask());
        Assert.Contains("业务表单描述符非法", publishError.Message, StringComparison.Ordinal);
        await publish.Repository.DidNotReceive().UpdatePublishStatusAsync(Arg.Any<IReadOnlyList<long>>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 业务表单_保存快照route取绑定而非载荷()
    {
        var save = CreateFixture();
        IReadOnlyList<FlowNode>? savedNodes = null;
        save.Repository.SyncGraphAsync(DefinitionId, Arg.Any<IReadOnlyList<FlowNode>>(),
            Arg.Any<IReadOnlyList<FlowSkip>>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                savedNodes = callInfo.Arg<IReadOnlyList<FlowNode>>();
                return Task.CompletedTask;
            });
        var handler = new SaveDesignerDefinitionCommandHandler(save.Repository, save.Semantic,
            new WorkflowSubProcessGraphValidator(save.Repository),
            new WorkflowDesignerFormService(save.Forms, []), Substitute.For<ICurrentUser>(), TimeProvider.System);

        await handler.Handle(new SaveDesignerDefinitionCommand(new DesignerSaveBo
        {
            ExpectedRevision = "0",
            Definition = ToJson(save.Nodes, save.Skips),
            Form = new DesignerSaveFormBo
            {
                Mode = "business",
                Route = "/bound/route",
                Descriptor = BusinessDescriptor()
            }
        }), CancellationToken.None);

        Assert.NotNull(savedNodes);
        var applyNode = savedNodes!.Single(node => node.NodeCode == FlowSkeleton.ApplyCode);
        using var snapshot = JsonDocument.Parse(
            WorkflowBusinessFormDescriptorValidator.Read(applyNode)!);
        Assert.Equal("/bound/route", snapshot.RootElement.GetProperty("route").GetString());
    }

    [Fact]
    public async Task 表单办理人_字段存在且类型匹配()
    {
        var fixture = CreateFixture();
        fixture.Apply.PermissionFlag = "formUser:formData.approver";
        Assert.Empty(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips));

        fixture.Apply.PermissionFlag = "formDept:formData.approver";
        Assert.Contains(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips),
            issue => issue.Message.Contains("需要 dept 类型字段", StringComparison.Ordinal));

        fixture.Apply.PermissionFlag = "formUser:formData.missing";
        Assert.Contains(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips),
            issue => issue.Message.Contains("未在绑定表单中声明", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 表单办理人_无表单绑定时明确拒绝()
    {
        var fixture = CreateFixture();
        fixture.Apply.FormBinding = null;
        fixture.Apply.PermissionFlag = "formUser:formData.approver";

        Assert.Contains(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips),
            issue => issue.Message.Contains("未绑定可校验的表单", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 业务表单办理人_使用描述符字段()
    {
        var fixture = CreateFixture();
        fixture.Apply.FormBinding = WorkflowFormBinding.Business("/business/demo")
            .ToStorageJson();
        WorkflowBusinessFormDescriptorValidator.Apply(fixture.Apply, BusinessDescriptor(), "/business/demo");
        fixture.Apply.PermissionFlag = "formUser:formData.amount";
        Assert.Contains(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips),
            issue => issue.Message.Contains("需要 user 类型字段", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 无表单_仅允许真实系统变量()
    {
        var fixture = CreateFixture();
        fixture.Apply.FormBinding = null;
        fixture.ApplyToEnd.SkipCondition = "spel@@businessId == 'B-1'";
        Assert.Empty(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips));

        fixture.ApplyToEnd.SkipCondition = "spel@@notRegistered == 1";
        Assert.Contains(await fixture.Semantic.ValidateAsync(fixture.Nodes, fixture.Skips),
            issue => issue.Message.Contains("未在绑定表单", StringComparison.Ordinal));
    }

    private static async Task AssertBlockedAsync(string? condition, string? permission, string error)
    {
        var save = CreateFixture();
        save.ApplyToEnd.SkipCondition = condition;
        save.Apply.Ext = PermissionExt(permission);
        var saveHandler = new SaveDesignerDefinitionCommandHandler(save.Repository, save.Semantic,
            new WorkflowSubProcessGraphValidator(save.Repository),
            new WorkflowDesignerFormService(save.Forms, []), Substitute.For<ICurrentUser>(), TimeProvider.System);
        var saveError = await Assert.ThrowsAsync<DomainException>(() =>
            saveHandler.Handle(new SaveDesignerDefinitionCommand(new DesignerSaveBo
            {
                ExpectedRevision = "0",
                Definition = ToJson(save.Nodes, save.Skips),
                Form = new DesignerSaveFormBo
                {
                    Mode = "ONLINE",
                    FormId = FormId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    FormVersionId = "7101"
                }
            }), CancellationToken.None).AsTask());
        Assert.Contains(error, saveError.Message);
        await save.Repository.DidNotReceive().AddAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
        await save.Repository.DidNotReceive().AddNodesAsync(Arg.Any<IReadOnlyList<FlowNode>>(), Arg.Any<CancellationToken>());

        var publish = CreateFixture();
        publish.ApplyToEnd.SkipCondition = condition;
        publish.Apply.Ext = PermissionExt(permission);
        var timer = new WorkflowTimerStartService(Substitute.For<IFlowEngineRepository>(), TimeProvider.System,
            Options.Create(new DisplayOptions()), NullLogger<WorkflowTimerStartService>.Instance);
        var publishHandler = new PublishFlowDefinitionCommandHandler(publish.Repository, publish.Semantic,
            publish.Forms, new WorkflowFormPublishService(publish.Forms, TimeProvider.System, [],
                Substitute.For<IBillCodeGenerator>()), Substitute.For<ICurrentUser>(), timer);
        var publishError = await Assert.ThrowsAsync<DomainException>(() =>
            publishHandler.Handle(new PublishFlowDefinitionCommand(DefinitionId,
                new PublishFlowDefinitionBo { ExpectedRevision = "0" }), CancellationToken.None).AsTask());
        Assert.Contains(error, publishError.Message);
        await publish.Repository.DidNotReceive().UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>());
        await publish.Repository.DidNotReceive().UpdatePublishStatusAsync(Arg.Any<IReadOnlyList<long>>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    private static string? PermissionExt(string? permission)
        => permission is null ? null : $"[{{\"code\":\"{WorkflowFormFieldPermissionConfig.ExtCode}\","
                                       + $"\"value\":{System.Text.Json.JsonSerializer.Serialize(permission)}}}]";

    private static DefJson ToJson(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips) => new()
    {
        Id = DefinitionId,
        FlowCode = "release-validation",
        FlowName = "发布校验",
        NodeList = nodes.Select(node => new NodeJson
        {
            NodeType = (int)node.NodeType,
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            PermissionFlag = node.PermissionFlag,
            NodeRatio = node.NodeRatio,
            Ext = node.Ext,
            FormBinding = WorkflowFormBindingMapper.ToDto(WorkflowFormBinding.FromStorage(node.FormBinding)),
            SkipList = skips.Where(skip => skip.NowNodeCode == node.NodeCode).Select(skip => new SkipJson
            {
                NowNodeCode = skip.NowNodeCode,
                NextNodeCode = skip.NextNodeCode,
                SkipName = skip.SkipName,
                SkipType = skip.SkipType,
                SkipCondition = skip.SkipCondition
            }).ToList()
        }).ToList()
    };

    /// <summary>编辑态输入（无 route）：route 由 Apply 按绑定注入。</summary>
    private static JsonElement BusinessDescriptor()
        => JsonSerializer.Deserialize<JsonElement>("""
            {
              "schemaVersion": "1",
              "engine": "business-descriptor",
              "fields": [{
                "field": "amount",
                "path": "amount",
                "title": "金额",
                "controlType": "inputNumber",
                "valueType": "number",
                "valueShape": "scalar",
                "allowedOperators": ["eq"],
                "conditionable": true,
                "permissionable": false,
                "serverOwned": false
              }]
            }
            """);

    private static Fixture CreateFixture()
    {
        var repository = Substitute.For<IFlowDefinitionRepository>();
        var forms = Substitute.For<IFlowFormRepository>();
        var definition = new FlowDefinition
        {
            Id = DefinitionId, FlowCode = "release-validation", FlowName = "发布校验",
            ModelValue = WorkflowConstants.DesignerModelMimic
        };
        var (nodes, skips) = FlowSkeleton.Build(DefinitionId);
        var apply = nodes.Single(node => node.NodeCode == FlowSkeleton.ApplyCode);
        apply.PermissionFlag = "${initiator}";
        apply.FormBinding = WorkflowFormBinding.Online(FormId, 7101).ToStorageJson();
        var applyToEnd = skips.Single(skip => skip.NowNodeCode == apply.NodeCode);
        var form = new FlowForm { Id = FormId, FormType = FlowForm.TypeInternal };
        var version = new FlowFormVersionRecord { Id = 7101, FormId = FormId, FormContent = Schema };
        repository.GetByFlowCodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowDefinition>>([]));
        repository.GetNodesAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowNode>>(nodes));
        repository.GetSkipsAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FlowSkip>>(skips));
        repository.GetAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(definition));
        repository.GetForUpdateAsync(DefinitionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowDefinition?>(definition));
        // 保存路径按乐观锁更新定义头；未显式配置时 NSubstitute 返回 false 会误触发并发冲突
        repository.UpdateAsync(Arg.Any<FlowDefinition>(), Arg.Any<CancellationToken>())
            .Returns(true);
        forms.GetAsync(FormId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FlowForm?>(form));
        forms.GetForUpdateAsync(FormId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FlowForm?>(form));
        forms.GetVersionAsync(7101, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowFormVersionRecord?>(version));
        var semantic = new WorkflowDesignerValidationService(forms,
            new WorkflowConditionValidator(Substitute.For<IDictService>(), []));
        return new Fixture(repository, forms, semantic, nodes, skips, apply, applyToEnd);
    }

    private sealed record Fixture(IFlowDefinitionRepository Repository, IFlowFormRepository Forms,
        WorkflowDesignerValidationService Semantic, IReadOnlyList<FlowNode> Nodes,
        IReadOnlyList<FlowSkip> Skips, FlowNode Apply, FlowSkip ApplyToEnd);
}
