using System.Text.Json;

using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>字段描述符构建与共同 fixture 的契约回归。</summary>
public sealed class WorkflowFormFieldDescriptorBuilderTests
{
    private const string FixtureSchema = """
        {
          "schemaVersion": 1,
          "engine": "form-create",
          "rule": [
            { "type": "textarea", "field": "reason", "title": "请假原因" },
            { "type": "inputNumber", "field": "amount", "title": "金额" },
            { "type": "switch", "field": "urgent", "title": "紧急" },
            {
              "type": "radio", "field": "leaveType", "title": "请假类型",
              "options": [
                { "label": "年假", "value": "annual" },
                { "label": "病假", "value": "sick" },
                { "label": "事假", "value": "personal", "disabled": true }
              ]
            },
            { "type": "userSelect", "field": "reviewer", "title": "复核人" },
            { "type": "userSelect", "field": "participants", "title": "参与人", "props": { "multiple": true } },
            { "type": "datePicker", "field": "range", "title": "请假日期", "props": { "type": "daterange", "valueFormat": "YYYY-MM-DD" } },
            { "type": "dictSelect", "field": "sex", "title": "性别", "props": { "dictType": "sys_user_gender" } },
            { "type": "remoteSelect", "field": "sourceDept", "title": "来源部门", "props": { "sourceKey": "department-options" } },
            { "type": "subForm", "field": "details", "title": "明细" },
            { "type": "billCode", "field": "billCode", "title": "单据编号" }
          ]
        }
        """;

    [Fact]
    public void 描述符构建结果与共同Fixture逐字段一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ContractPath()));
        var expectedFields = document.RootElement.GetProperty("fields").EnumerateArray().ToArray();
        var actualFields = WorkflowFormFieldDescriptorBuilder.Build(FixtureSchema);

        Assert.Equal(WorkflowFieldDescriptorContract.Version,
            document.RootElement.GetProperty("descriptorVersion").GetInt32());
        Assert.Equal(expectedFields.Length, actualFields.Count);
        for (var index = 0; index < expectedFields.Length; index++)
        {
            AssertDescriptor(expectedFields[index], actualFields[index]);
            Assert.Null(WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(actualFields[index]));
        }
    }

    [Theory]
    [InlineData("radio", "string")]
    [InlineData("radio", "number")]
    [InlineData("radio", "boolean")]
    [InlineData("select", "string")]
    [InlineData("select", "number")]
    [InlineData("select", "boolean")]
    [InlineData("aTreeSelect", "string")]
    [InlineData("aTreeSelect", "number")]
    [InlineData("aTreeSelect", "boolean")]
    [InlineData("checkbox", "string")]
    [InlineData("checkbox", "number")]
    [InlineData("checkbox", "boolean")]
    public void 静态选项按真实标量类型派生且保存通过(string control, string valueType)
    {
        var schema = Envelope(Rule(control, "choice", options: OptionsFor(valueType)));

        WorkflowFormRuleValidator.ValidateSchema(schema);
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(schema));

        Assert.Equal(valueType, descriptor.ValueType);
        Assert.Equal(control == "checkbox" ? WorkflowFieldValueShapes.MultiSelect : WorkflowFieldValueShapes.SingleSelect,
            descriptor.ValueShape);
        string[] expectedOperators = control == "checkbox" ? ["in", "notIn"] : ["eq", "ne"];
        Assert.Equal(expectedOperators, descriptor.AllowedOperators);
        bool? expectedMultiple = control == "checkbox" ? true : null;
        Assert.Equal(expectedMultiple, descriptor.Multiple);
        Assert.Equal("static", descriptor.OptionSource?.Kind);
        Assert.Equal(2, descriptor.Options?.Count);
        Assert.Null(WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor));
        foreach (var option in descriptor.Options ?? [])
        {
            Assert.Equal(valueType, OptionValueType(option.Value));
        }
    }

    [Theory]
    [InlineData("radio")]
    [InlineData("select")]
    [InlineData("aTreeSelect")]
    [InlineData("checkbox")]
    public void 无有效静态选项时保留控件默认字符串语义(string control)
    {
        foreach (var options in new string?[] { null, "[]", "[{\"label\":\"对象\",\"value\":{\"id\":1}}]" })
        {
            var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
                Envelope(Rule(control, "choice", options: options))));

            Assert.Equal(WorkflowFieldValueTypes.Text, descriptor.ValueType);
            Assert.Null(descriptor.Options);
            Assert.Null(descriptor.OptionSource);
            Assert.Null(WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor));
        }
    }

    [Theory]
    [InlineData("select", "[{\"value\":1},{\"value\":\"1\"}]")]
    [InlineData("radio", "[{\"value\":true},{\"value\":\"true\"}]")]
    [InlineData("aTreeSelect", "[{\"value\":1},{\"value\":false}]")]
    [InlineData("checkbox", "[{\"value\":\"x\"},{\"value\":2}]")]
    public void 保存校验明确拒绝混合静态选项类型(string control, string options)
    {
        var schema = Envelope(Rule(control, "mixed", options: options));
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(schema));

        Assert.Equal("静态选项值类型必须一致",
            WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor));
        var error = Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(schema));
        Assert.Contains("字段 mixed", error.Message);
        Assert.Contains("静态选项值类型必须一致", error.Message);
    }

    [Fact]
    public void 子表单内混合静态选项同样阻断保存()
    {
        var child = Rule("select", "mixed", options: "[{\"value\":1},{\"value\":false}]");
        var schema = Envelope(Rule("group", "items", props: $"\"rule\":[{child}]"));

        var error = Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(schema));
        Assert.Contains("字段 items.mixed", error.Message);
        Assert.Contains("静态选项值类型必须一致", error.Message);
    }

    [Fact]
    public async Task 保存表单在混合静态选项校验失败时不更新版本()
    {
        var forms = Substitute.For<IFlowFormRepository>();
        var form = FlowForm.Create("leave_form", "请假表单", FlowForm.TypeInternal, null, null);
        form.Id = 1;
        var version = FlowFormVersionRecord.CreateDraft(form.Id, 1, Envelope(Rule("input", "reason")));
        forms.GetAsync(form.Id, default).Returns(form);
        forms.GetWorkingVersionAsync(form.Id, default).Returns(version);
        var handler = new SaveFormContentCommandHandler(forms, []);
        var command = new SaveFormContentCommand(new FlowFormContentBo
        {
            Id = form.Id,
            FormContent = Envelope(Rule("checkbox", "mixed", options: "[{\"value\":true},{\"value\":1}]"))
        });

        var error = await Assert.ThrowsAsync<DomainException>(async () => await handler.Handle(command, default));

        Assert.Contains("静态选项值类型必须一致", error.Message);
        Assert.Equal(Envelope(Rule("input", "reason")), version.FormContent);
        await forms.DidNotReceive().SaveVersionContentAsync(Arg.Any<FlowFormVersionRecord>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 发布表单在混合静态选项校验失败时保持草稿状态()
    {
        var forms = Substitute.For<IFlowFormRepository>();
        var form = FlowForm.Create("leave_form", "请假表单", FlowForm.TypeInternal, null, null);
        form.Id = 1;
        var version = FlowFormVersionRecord.CreateDraft(form.Id, 1,
            Envelope(Rule("radio", "mixed", options: "[{\"value\":false},{\"value\":\"false\"}]")));
        forms.GetAsync(form.Id, default).Returns(form);
        forms.GetForUpdateAsync(form.Id, default).Returns(form);
        forms.GetVersionsAsync(form.Id, default).Returns(new[] { version });
        forms.GetVersionAsync(version.Id, default).Returns(version);
        var publishService = new WorkflowFormPublishService(forms, TimeProvider.System, [],
            Substitute.For<IBillCodeGenerator>());
        var handler = new PublishFlowFormCommandHandler(forms, publishService);

        var error = await Assert.ThrowsAsync<DomainException>(async () => await handler.Handle(
            new PublishFlowFormCommand(form.Id), default));

        Assert.Contains("静态选项值类型必须一致", error.Message);
        Assert.True(version.IsDraft());
        Assert.Null(version.PublishedAt);
        await forms.DidNotReceive().PublishAsync(Arg.Any<FlowForm>(), Arg.Any<FlowFormVersionRecord>(),
            Arg.Any<FlowFormPublishExpected>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 描述符校验拒绝选项值与字段值类型不一致()
    {
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
            Envelope(Rule("select", "priority", options: OptionsFor("number")))));

        var error = WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor with
        {
            ValueType = WorkflowFieldValueTypes.Text
        });

        Assert.Equal("静态选项值与字段值类型不一致", error);
    }

    [Fact]
    public void 描述符结构校验拒绝非法字段路径与空标题()
    {
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
            Envelope(Rule("input", "amount"))));

        Assert.Equal("字段名非法", WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor with
        {
            Field = "__proto__",
            Path = "__proto__"
        }));
        Assert.Equal("字段路径非法或末段与字段名不一致",
            WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor with { Path = "other" }));
        Assert.Equal("字段标题不能为空",
            WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor with { Title = " " }));
        Assert.Equal("字段控件类型不能为空",
            WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor with { ControlType = "" }));
    }

    [Fact]
    public void 动态来源夹带静态选项时返回对应契约错误()
    {
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
            Envelope(Rule("select", "priority", options: OptionsFor("string")))));

        Assert.Equal("字典选项不得复制静态选项",
            WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor with
            {
                OptionSource = new WorkflowFieldOptionSource("dict", DictType: "sys_user_gender")
            }));
        Assert.Equal("远程选项不得复制静态选项",
            WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor with
            {
                OptionSource = new WorkflowFieldOptionSource("remote", SourceKey: "department-options")
            }));
        Assert.Equal("远程选项来源非法",
            WorkflowFormFieldDescriptorBuilder.ValidateDescriptor(descriptor with
            {
                Options = null,
                OptionSource = new WorkflowFieldOptionSource("remote", SourceKey: "https://example.com")
            }));
    }

    [Fact]
    public void 布尔选项保留布尔值且默认标签使用JSON文本()
    {
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
            Envelope(Rule("radio", "confirmed", options: "[{\"value\":true},{\"value\":false}]"))));

        Assert.Equal(WorkflowFieldValueTypes.Boolean, descriptor.ValueType);
        bool[] expectedValues = [true, false];
        string[] expectedLabels = ["true", "false"];
        Assert.Equal(expectedValues, descriptor.Options?.Select(option => Assert.IsType<bool>(option.Value)));
        Assert.Equal(expectedLabels, descriptor.Options?.Select(option => option.Label));
    }

    [Fact]
    public void 字典与远程来源不复制静态选项并Trim来源标识()
    {
        var fields = WorkflowFormFieldDescriptorBuilder.Build(Envelope(
            Rule("dictSelect", "sex", props: "\"dictType\":\" sys_user_gender \"", options: OptionsFor("string")),
            Rule("remoteSelect", "sourceDept", props: "\"sourceKey\":\" department-options \"",
                options: OptionsFor("string")),
            Rule("remoteSelect", "invalidSource", props: "\"sourceKey\":\"https://example.com\""))).ToArray();

        Assert.Equal(WorkflowFieldValueTypes.Text, fields[0].ValueType);
        Assert.Null(fields[0].Options);
        Assert.Equal("sys_user_gender", fields[0].OptionSource?.DictType);
        Assert.Equal(WorkflowFieldValueTypes.Dept, fields[1].ValueType);
        Assert.Null(fields[1].Options);
        Assert.Equal("department-options", fields[1].OptionSource?.SourceKey);
        Assert.Equal(WorkflowFieldValueTypes.Dept, fields[2].ValueType);
        Assert.Null(fields[2].OptionSource);
    }

    [Theory]
    [InlineData("group")]
    [InlineData("subForm")]
    public void 子表单容器语义与前端一致(string control)
    {
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
            Envelope(Rule(control, "details"))));

        Assert.Equal(WorkflowFieldValueTypes.Composite, descriptor.ValueType);
        Assert.Equal(WorkflowFieldValueShapes.Composite, descriptor.ValueShape);
        Assert.Empty(descriptor.AllowedOperators);
        Assert.False(descriptor.Conditionable);
        Assert.False(descriptor.Permissionable);
        Assert.False(descriptor.ServerOwned);
        Assert.Equal("子表单容器不支持字段条件", descriptor.UnsupportedReason);
    }

    [Fact]
    public void 已登记级联控件使用专用不支持原因()
    {
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
            Envelope(Rule("cascader", "region"))));

        Assert.False(descriptor.Conditionable);
        Assert.Equal("级联值包含路径数组，不支持字段条件", descriptor.UnsupportedReason);
    }

    [Fact]
    public void 滑块区间不额外声明多选标记()
    {
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
            Envelope(Rule("slider", "score", props: "\"range\":true"))));

        Assert.Equal(WorkflowFieldValueTypes.Number, descriptor.ValueType);
        Assert.Equal(WorkflowFieldValueShapes.Range, descriptor.ValueShape);
        string[] expectedOperators = ["between", "notBetween"];
        Assert.Equal(expectedOperators, descriptor.AllowedOperators);
        Assert.Null(descriptor.Multiple);
    }

    [Theory]
    [InlineData("input")]
    [InlineData("upload")]
    public void 不支持多选的控件忽略多选属性(string control)
    {
        var descriptor = Assert.Single(WorkflowFormFieldDescriptorBuilder.Build(
            Envelope(Rule(control, "value", props: "\"multiple\":true"))));

        Assert.Null(descriptor.Multiple);
    }

    private static void AssertDescriptor(JsonElement expected, WorkflowFieldDescriptor actual)
    {
        Assert.Equal(expected.GetProperty("field").GetString(), actual.Field);
        Assert.Equal(expected.GetProperty("path").GetString(), actual.Path);
        Assert.Equal(expected.GetProperty("title").GetString(), actual.Title);
        Assert.Equal(expected.GetProperty("controlType").GetString(), actual.ControlType);
        Assert.Equal(expected.GetProperty("valueType").GetString(), actual.ValueType);
        Assert.Equal(expected.GetProperty("valueShape").GetString(), actual.ValueShape);
        Assert.Equal(expected.GetProperty("allowedOperators").EnumerateArray().Select(item => item.GetString()!),
            actual.AllowedOperators);
        Assert.Equal(expected.GetProperty("conditionable").GetBoolean(), actual.Conditionable);
        Assert.Equal(expected.GetProperty("permissionable").GetBoolean(), actual.Permissionable);
        Assert.Equal(expected.GetProperty("serverOwned").GetBoolean(), actual.ServerOwned);

        if (expected.TryGetProperty("multiple", out var multiple))
        {
            Assert.Equal(multiple.GetBoolean(), actual.Multiple);
        }
        else
        {
            Assert.Null(actual.Multiple);
        }

        if (expected.TryGetProperty("options", out var expectedOptions))
        {
            var options = Assert.IsAssignableFrom<IReadOnlyList<WorkflowFieldOption>>(actual.Options);
            var items = expectedOptions.EnumerateArray().ToArray();
            Assert.Equal(items.Length, options.Count);
            for (var index = 0; index < items.Length; index++)
            {
                Assert.Equal(items[index].GetProperty("label").GetString(), options[index].Label);
                AssertOptionValue(items[index].GetProperty("value"), options[index].Value);
                if (items[index].TryGetProperty("disabled", out var disabled))
                {
                    Assert.Equal(disabled.GetBoolean(), options[index].Disabled);
                }
                else
                {
                    Assert.Null(options[index].Disabled);
                }
            }
        }
        else
        {
            Assert.Null(actual.Options);
        }

        if (expected.TryGetProperty("optionSource", out var expectedSource))
        {
            var source = Assert.IsType<WorkflowFieldOptionSource>(actual.OptionSource);
            Assert.Equal(expectedSource.GetProperty("kind").GetString(), source.Kind);
            Assert.Equal(expectedSource.TryGetProperty("dictType", out var dictType) ? dictType.GetString() : null,
                source.DictType);
            Assert.Equal(expectedSource.TryGetProperty("sourceKey", out var sourceKey) ? sourceKey.GetString() : null,
                source.SourceKey);
        }
        else
        {
            Assert.Null(actual.OptionSource);
        }

        Assert.Equal(expected.TryGetProperty("unsupportedReason", out var reason) ? reason.GetString() : null,
            actual.UnsupportedReason);
    }

    private static void AssertOptionValue(JsonElement expected, object actual) => Assert.Equal(expected.ValueKind switch
    {
        JsonValueKind.String => Assert.IsType<string>(actual),
        JsonValueKind.Number => Assert.IsType<decimal>(actual),
        JsonValueKind.True => Assert.IsType<bool>(actual),
        JsonValueKind.False => Assert.IsType<bool>(actual),
        _ => throw new JsonException("共同 fixture 的静态选项值必须是 JSON 标量")
    }, actual);

    private static string? OptionValueType(object? value) => value switch
    {
        string => WorkflowFieldValueTypes.Text,
        bool => WorkflowFieldValueTypes.Boolean,
        decimal => WorkflowFieldValueTypes.Number,
        _ => null
    };

    private static string OptionsFor(string valueType) => valueType switch
    {
        WorkflowFieldValueTypes.Text => "[{\"label\":\"低\",\"value\":\"low\"},{\"label\":\"高\",\"value\":\"high\"}]",
        WorkflowFieldValueTypes.Number => "[{\"label\":\"低\",\"value\":1},{\"label\":\"高\",\"value\":2}]",
        WorkflowFieldValueTypes.Boolean => "[{\"label\":\"否\",\"value\":false},{\"label\":\"是\",\"value\":true}]",
        _ => throw new ArgumentOutOfRangeException(nameof(valueType))
    };

    private static string Rule(string type, string field, string? props = null, string? options = null)
    {
        var propsJson = props is null ? string.Empty : $",\"props\":{{{props}}}";
        var optionsJson = options is null ? string.Empty : $",\"options\":{options}";
        return $"{{\"type\":\"{type}\",\"field\":\"{field}\",\"title\":\"{field}\"{propsJson}{optionsJson}}}";
    }

    private static string Envelope(params string[] rules) =>
        $"{{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[{string.Join(',', rules)}],\"option\":{{}}}}";

    private static string ContractPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "docs", "contracts", "workflow-form-field-descriptors.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("未找到 docs/contracts/workflow-form-field-descriptors.json");
    }
}
