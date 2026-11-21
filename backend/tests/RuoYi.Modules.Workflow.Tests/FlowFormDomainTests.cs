using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Modules.Workflow.Tests;

/// <summary>表单库领域不变量：生命周期、草稿限定、类型与路径组合、复制新版本。</summary>
public sealed class FlowFormDomainTests
{
    private static FlowForm NewDraft() => FlowForm.Create("leave_form", "请假表单", FlowForm.TypeInternal, null, null);

    [Fact]
    public void 创建_默认草稿且版本为一()
    {
        var form = NewDraft();
        Assert.Equal(FlowForm.Draft, form.IsPublish);
        Assert.Equal("v1", form.Version);
        Assert.True(form.IsDraft());
    }

    [Fact]
    public void 创建_非法编码被拒绝()
    {
        Assert.Throws<DomainException>(() => FlowForm.Create("1bad", "表单", FlowForm.TypeInternal, null, null));
        Assert.Throws<DomainException>(() => FlowForm.Create("bad-code", "表单", FlowForm.TypeInternal, null, null));
    }

    [Fact]
    public void 创建_内置表单不允许路径_外挂表单必须有路径()
    {
        Assert.Throws<DomainException>(() => FlowForm.Create("a1", "表单", FlowForm.TypeInternal, "/x", null));
        Assert.Throws<DomainException>(() => FlowForm.Create("a2", "表单", FlowForm.TypeExternal, null, null));
        var external = FlowForm.Create("a3", "表单", FlowForm.TypeExternal, "/workflow/leave", null);
        Assert.Equal("/workflow/leave", external.FormPath);
    }

    [Fact]
    public void 发布_必须有内容且不可重复发布()
    {
        var form = NewDraft();
        Assert.Throws<DomainException>(form.Publish);

        form.SaveContent(ValidRule);
        form.Publish();
        Assert.Equal(FlowForm.Published, form.IsPublish);
        Assert.Throws<DomainException>(form.Publish);
    }

    [Fact]
    public void 已发布与已失效_均不可修改内容或基础信息()
    {
        var form = NewDraft();
        form.SaveContent(ValidRule);
        form.Publish();
        Assert.Throws<DomainException>(() => form.SaveContent(ValidRule));
        Assert.Throws<DomainException>(() => form.UpdateBasicInfo("改名", FlowForm.TypeInternal, null, null));

        form.Invalidate();
        Assert.Throws<DomainException>(() => form.SaveContent(ValidRule));
        Assert.Throws<DomainException>(() => form.UpdateBasicInfo("改名", FlowForm.TypeInternal, null, null));
        Assert.Throws<DomainException>(form.Publish);
    }

    [Fact]
    public void 复制_生成同编码新版本草稿并保留内容()
    {
        var form = NewDraft();
        form.SaveContent(ValidRule);
        form.Publish();

        var copy = form.CopyAsNewVersion("v2");
        Assert.Equal(form.FormCode, copy.FormCode);
        Assert.Equal("v2", copy.Version);
        Assert.Equal(FlowForm.Draft, copy.IsPublish);
        Assert.Equal(ValidRule, copy.FormContent);
        Assert.Contains("副本", copy.FormName);
    }

    [Theory]
    [InlineData("v1", "v2")]
    [InlineData("V3", "v4")]
    [InlineData("draft", "v1")]
    public void 新版本号_按可解析的最大版本递增(string existing, string expected)
    {
        Assert.Equal(expected, FlowFormVersion.Next([existing]));
    }

    [Theory]
    [InlineData(null, null, "Y", "12", 12L)]
    [InlineData("", null, "Y", "12", 12L)]
    [InlineData("Y", "8", "Y", "12", 8L)]
    [InlineData("N", "/workflow/leave", "Y", "12", null)]
    [InlineData(null, null, "N", "/workflow/leave", null)]
    public void 表单解析_节点优先且空值回退定义级(string? nodeCustom, string? nodePath,
        string? definitionCustom, string? definitionPath, long? expected)
    {
        Assert.Equal(expected, WorkflowFormRules.ResolveFormId(nodeCustom, nodePath, definitionCustom, definitionPath));
    }

    private const string ValidRule =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":[{\"type\":\"input\",\"field\":\"reason\",\"title\":\"事由\"}],\"option\":{}}";
}
