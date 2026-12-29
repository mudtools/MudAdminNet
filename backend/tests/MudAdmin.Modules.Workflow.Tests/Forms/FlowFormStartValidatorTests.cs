using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>在线表单发起校验：标题必填/长度上限（实例列表按标题展示）</summary>
public class FlowFormStartValidatorTests
{
    private readonly StartOnlineFormFlowCommandValidator _validator = new();

    private static StartOnlineFormFlowCommand Command(string? title, long? definitionId = 1)
        => new(new OnlineFormStartBo
        {
            DefinitionId = definitionId,
            ExpectedRevision = "0",
            BusinessTitle = title
        });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void 标题为空应拒绝(string? title)
    {
        var result = _validator.Validate(Command(title));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "流程标题不能为空");
    }

    [Fact]
    public void 标题超长应拒绝()
    {
        var result = _validator.Validate(Command(new string('题', 1001)));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "流程标题不能超过1000个字符");
    }

    [Fact]
    public void 完整入参通过()
    {
        var result = _validator.Validate(Command("请假申请 - 2026-11-23"));

        Assert.True(result.IsValid);
    }
}
