using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>表单领域不变量：表头生命周期、版本草稿限定、类型与路径组合、版本号递增。</summary>
public sealed class FlowFormDomainTests
{
    private static FlowForm NewDraft() => FlowForm.Create("leave_form", "请假表单", FlowForm.TypeInternal, null, null);

    [Fact]
    public void 创建_表头默认草稿且无当前版本()
    {
        var form = NewDraft();
        Assert.Equal(FlowForm.Draft, form.IsPublish);
        Assert.Null(form.CurrentVersionId);
        Assert.True(form.IsDraft());
    }

    [Fact]
    public void 创建_非法编码被拒绝()
    {
        Assert.Throws<DomainException>(() => FlowForm.Create("1bad", "表单", FlowForm.TypeInternal, null, null));
        Assert.Throws<DomainException>(() => FlowForm.Create("bad-code", "表单", FlowForm.TypeInternal, null, null));
    }

    [Fact]
    public void 创建_内置表单不允许路径_业务表单必须有路径()
    {
        Assert.Throws<DomainException>(() => FlowForm.Create("a1", "表单", FlowForm.TypeInternal, "/x", null));
        Assert.Throws<DomainException>(() => FlowForm.Create("a2", "表单", FlowForm.TypeBusiness, null, null));
        var business = FlowForm.Create("a3", "表单", FlowForm.TypeBusiness, "/workflow/leave", null);
        Assert.Equal("/workflow/leave", business.FormPath);
    }

    [Fact]
    public void 版本发布_发布后不可改内容且不可重复发布()
    {
        var version = FlowFormVersionRecord.CreateDraft(1, 1, ValidRule);
        Assert.True(version.IsDraft());

        version.Publish(DateTime.UtcNow);
        Assert.Equal(FlowFormVersionRecord.Published, version.IsPublish);
        Assert.NotNull(version.PublishedAt);
        Assert.Throws<DomainException>(() => version.SaveContent(ValidRule));
        Assert.Throws<DomainException>(() => version.Publish(DateTime.UtcNow));

        version.Invalidate();
        Assert.Equal(FlowFormVersionRecord.Invalid, version.IsPublish);
        Assert.Throws<DomainException>(() => version.Publish(DateTime.UtcNow));
    }

    [Fact]
    public void 表头发布_固定当前版本且已发布不可改基础信息()
    {
        var form = NewDraft();
        form.MarkPublished(1001);
        Assert.Equal(FlowForm.Published, form.IsPublish);
        Assert.Equal(1001, form.CurrentVersionId);

        // 已发布表头发布新版本：仅切换当前版本（旧版本失效由仓储同一事务处理）；名称/分类等基础信息仍可调整
        form.UpdateBasicInfo("改名", FlowForm.TypeInternal, null, null);
        Assert.Equal("改名", form.FormName);
        form.MarkPublished(1002);
        Assert.Equal(1002, form.CurrentVersionId);

        form.Invalidate();
        Assert.Equal(FlowForm.Invalid, form.IsPublish);
        Assert.Throws<DomainException>(() => form.UpdateBasicInfo("改名", FlowForm.TypeInternal, null, null));
        Assert.Throws<DomainException>(() => form.MarkPublished(1003));
    }

    [Theory]
    [InlineData(new int[0], 1)]
    [InlineData(new[] { 1 }, 2)]
    [InlineData(new[] { 1, 3, 2 }, 4)]
    public void 新版本号_按最大版本递增(int[] existing, int expected)
    {
        Assert.Equal(expected, FlowFormVersion.Next(existing));
    }

    [Theory]
    [InlineData("v1", 1)]
    [InlineData("V3", 3)]
    [InlineData("7", 7)]
    [InlineData("draft", null)]
    [InlineData(null, null)]
    public void 展示版本号_解析与格式化(string? display, int? expected)
    {
        Assert.Equal(expected, FlowFormVersion.Parse(display));
        if (expected is { } value)
        {
            Assert.Equal($"v{value}", FlowFormVersion.Format(value));
        }
    }

    private const string ValidRule =
        "{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":[{\"type\":\"input\",\"field\":\"reason\",\"title\":\"事由\"}],\"option\":{}}";
}
