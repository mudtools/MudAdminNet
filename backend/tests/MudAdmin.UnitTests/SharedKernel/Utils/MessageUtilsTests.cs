using System.Globalization;

using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.UnitTests.SharedKernel.Utils;

public class MessageUtilsTests
{
    [Theory]
    [InlineData("zh-CN", "系统异常，请联系管理员")]
    [InlineData("en-US", "System error. Please contact your administrator.")]
    public void Message_ShouldUseCurrentUiCulture(string cultureName, string expected)
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(cultureName);
            Assert.Equal(expected, MessageUtils.Message("error.system"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void Message_ShouldFallbackWhenKeyMissing()
    {
        Assert.Equal("fallback", MessageUtils.Message("error.NOT_EXISTS", "fallback"));
    }

    [Fact]
    public void Message_ShouldTranslateStableErrorCode()
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            Assert.Equal(
                "The task has already been processed.",
                MessageUtils.Message("error.TASK_ALREADY_PROCESSED"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }
}
