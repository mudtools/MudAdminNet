using Microsoft.AspNetCore.Http;

using MudAdmin.Api.Pipeline;

namespace MudAdmin.IntegrationTests.Web;

[Trait("Category", "Component")]
public class LocalizationProviderTests
{
    [Theory]
    [InlineData("zh_CN", "zh-CN")]
    [InlineData("en_US", "en-US")]
    [InlineData("en", "en-US")]
    [InlineData("zh-Hans-CN", "zh-CN")]
    [InlineData("en-US,en;q=0.9", "en-US")]
    [InlineData("fr-FR", "fr-FR")]
    [InlineData("", null)]
    public void Normalize_ShouldConvertToSupportedCulture(string input, string? expected)
    {
        Assert.Equal(expected, LanguageHeaderRequestCultureProvider.Normalize(input));
    }

    [Fact]
    public async Task DetermineProviderCultureResult_ShouldPreferContentLanguage()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["Content-Language"] = "en_US";
        context.Request.Headers["Accept-Language"] = "zh-CN";
        context.Request.QueryString = new QueryString("?lang=zh-CN");

        var provider = new LanguageHeaderRequestCultureProvider();
        var result = await provider.DetermineProviderCultureResult(context);

        Assert.NotNull(result);
        Assert.Equal("en-US", result!.Cultures[0].Value);
    }

    [Fact]
    public async Task DetermineProviderCultureResult_ShouldFallbackToQuery()
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString("?lang=en");

        var provider = new LanguageHeaderRequestCultureProvider();
        var result = await provider.DetermineProviderCultureResult(context);

        Assert.NotNull(result);
        Assert.Equal("en-US", result!.Cultures[0].Value);
    }
}
