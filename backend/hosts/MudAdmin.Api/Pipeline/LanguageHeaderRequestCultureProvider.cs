using System.Globalization;

using Microsoft.AspNetCore.Localization;

namespace MudAdmin.Api.Pipeline;

/// <summary>
/// 语言协商（对应源端 LocaleResolver）：优先 <c>Content-Language</c>（兼容 Java 端下划线写法），
/// 其次标准 <c>Accept-Language</c>，再次 <c>?lang=</c>；统一归一化为受支持的 BCP-47 区域名。
/// 解析失败返回 null，继续交给后续 Provider 或默认语言。
/// </summary>
public sealed class LanguageHeaderRequestCultureProvider : RequestCultureProvider
{
    private static readonly string[] HeaderNames = ["Content-Language", "Accept-Language"];

    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
    {
        foreach (var headerName in HeaderNames)
        {
            var raw = httpContext.Request.Headers[headerName].FirstOrDefault();
            var culture = Normalize(raw);
            if (culture is not null)
            {
                return Task.FromResult<ProviderCultureResult?>(new ProviderCultureResult(culture, culture));
            }
        }

        var queryCulture = Normalize(httpContext.Request.Query["lang"].FirstOrDefault());
        return Task.FromResult(queryCulture is null
            ? null
            : new ProviderCultureResult(queryCulture, queryCulture));
    }

    /// <summary>把 <c>zh_CN</c> / <c>en</c> / <c>en-US,en;q=0.9</c> 归一化为受支持的区域名。</summary>
    internal static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var candidate = value.Split(',')[0].Split(';')[0].Trim().Replace('_', '-');
        if (candidate.Length == 0)
        {
            return null;
        }

        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(candidate);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }

        return culture.TwoLetterISOLanguageName switch
        {
            "zh" => "zh-CN",
            "en" => "en-US",
            _ => culture.Name
        };
    }
}
