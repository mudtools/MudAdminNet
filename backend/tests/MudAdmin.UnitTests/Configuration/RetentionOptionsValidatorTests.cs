using MudAdmin.Infrastructure.Configuration;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// 保留期启动校验（docs/需求说明-01-系统基础设施.md FR-2.2）：
/// <c>&lt;= 0</c> 是合法语义（不自动清理），越界上限拒绝启动。
/// </summary>
public sealed class RetentionOptionsValidatorTests
{
    private static readonly RetentionOptionsValidator Validator = new();

    [Fact]
    public void 默认值应通过校验()
        => Assert.True(Validator.Validate(null, new RetentionOptions()).Succeeded);

    [Fact]
    public void 非正天数表示不清理属合法配置()
    {
        var result = Validator.Validate(null, new RetentionOptions
        {
            OperLogDays = 0,
            LoginLogDays = -1,
            DocumentRecycleDays = 0
        });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void 恰好等于上限应通过()
        => Assert.True(Validator.Validate(null, new RetentionOptions
        {
            JobLogDays = RetentionOptions.MaxDays
        }).Succeeded);

    [Fact]
    public void 超过上限应拒绝启动并指出键名()
    {
        var result = Validator.Validate(null, new RetentionOptions
        {
            AiChatSessionDays = RetentionOptions.MaxDays + 1
        });

        Assert.True(result.Failed);
        Assert.Contains("AiChatSessionDays", result.FailureMessage);
        Assert.Contains(RetentionOptions.MaxDays.ToString(System.Globalization.CultureInfo.InvariantCulture),
            result.FailureMessage);
    }

    [Fact]
    public void 多项越界应一次性全部列出()
    {
        var result = Validator.Validate(null, new RetentionOptions
        {
            OperLogDays = RetentionOptions.MaxDays + 1,
            SkillPackageGraceDays = RetentionOptions.MaxDays + 2
        });

        Assert.True(result.Failed);
        Assert.Contains("OperLogDays", result.FailureMessage);
        Assert.Contains("SkillPackageGraceDays", result.FailureMessage);
    }
}
