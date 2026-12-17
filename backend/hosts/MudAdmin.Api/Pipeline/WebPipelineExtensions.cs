using System.Globalization;
using System.IO.Compression;

using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Middleware;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Pipeline;

/// <summary>
/// 请求管道的横切装配（docs/需求说明-01-系统基础设施.md 第 2/3/4/7/8/11/13 级）：
/// HTTPS 跳转、响应压缩、CORS、XSS、请求本地化、clientid、限流。
/// 中间件顺序在 Program.cs 显式声明（顺序即契约），本类只负责服务注册与 Use 扩展。
/// </summary>
public static class WebPipelineExtensions
{
    /// <summary>注册管道所需的全部服务（含配置绑定与启动期校验）</summary>
    public static IServiceCollection AddMudAdminWebPipeline(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<CorsOptions>(configuration.GetSection(CorsOptions.SectionName));
        services.Configure<XssOptions>(configuration.GetSection(XssOptions.SectionName));
        services.Configure<LocalizationOptions>(configuration.GetSection(LocalizationOptions.SectionName));
        services.Configure<ClientCheckOptions>(configuration.GetSection(ClientCheckOptions.SectionName));
        services.Configure<RateLimitOptions>(configuration.GetSection(RateLimitOptions.SectionName));

        AddResponseCompression(services);
        AddCors(services, configuration);
        AddLocalization(services, configuration);

        return services;
    }

    /// <summary>响应压缩（源端未开启，.NET 原生能力；SSE 走 text/event-stream 不在 MIME 白名单，不会被缓冲）</summary>
    private static void AddResponseCompression(IServiceCollection services)
    {
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes =
            [
                "application/json",
                "application/json; charset=utf-8",
                "application/javascript",
                "application/xml",
                "application/xhtml+xml",
                "text/html",
                "text/css",
                "text/plain",
                "text/xml",
                "image/svg+xml",
                "application/wasm",
            ];
        });
        services.Configure<BrotliCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Fastest);
    }

    /// <summary>跨域（源 ResourcesConfig#corsFilter）：默认任意来源 + 允许凭证，可用配置收紧</summary>
    private static void AddCors(IServiceCollection services, IConfiguration configuration)
    {
        var cors = configuration.GetSection(CorsOptions.SectionName).Get<CorsOptions>() ?? new CorsOptions();
        if (!cors.Enabled)
        {
            return;
        }

        services.AddCors(options => options.AddPolicy(CorsOptions.PolicyName, builder =>
        {
            // 浏览器的 CORS 规范：AllowAnyOrigin 与 AllowCredentials 互斥，
            // 源端 allowedOriginPatterns("*") + allowCredentials(true) 等价于"回显 Origin"
            if (cors.AllowAnyOrigin)
            {
                if (cors.AllowCredentials)
                {
                    builder.SetIsOriginAllowed(_ => true);
                }
                else
                {
                    builder.AllowAnyOrigin();
                }
            }
            else
            {
                builder.WithOrigins(cors.AllowedOrigins);
            }

            if (cors.AllowCredentials)
            {
                builder.AllowCredentials();
            }

            if (cors.AllowedHeaders.Length > 0)
            {
                builder.WithHeaders(cors.AllowedHeaders);
            }
            else
            {
                builder.AllowAnyHeader();
            }

            if (cors.AllowedMethods.Length > 0)
            {
                builder.WithMethods(cors.AllowedMethods);
            }
            else
            {
                builder.AllowAnyMethod();
            }

            if (cors.ExposedHeaders.Length > 0)
            {
                builder.WithExposedHeaders(cors.ExposedHeaders);
            }

            builder.SetPreflightMaxAge(TimeSpan.FromSeconds(Math.Max(cors.MaxAgeSeconds, 0)));
        }));
    }

    /// <summary>请求本地化（源 MessageSource + LocaleResolver）：Accept-Language → CultureInfo.CurrentCulture</summary>
    private static void AddLocalization(IServiceCollection services, IConfiguration configuration)
    {
        var localization = configuration.GetSection(LocalizationOptions.SectionName).Get<LocalizationOptions>()
                           ?? new LocalizationOptions();

        services.AddLocalization();
        services.Configure<Microsoft.AspNetCore.Builder.RequestLocalizationOptions>(options =>
        {
            var defaultCulture = CultureInfo.GetCultureInfo(
                string.IsNullOrWhiteSpace(localization.DefaultCulture) ? "zh-CN" : localization.DefaultCulture);
            var cultures = (localization.SupportedCultures.Length == 0
                    ? new[] { defaultCulture.Name }
                    : localization.SupportedCultures)
                .Select(CultureInfo.GetCultureInfo)
                .ToList();
            if (!cultures.Any(culture => string.Equals(culture.Name, defaultCulture.Name,
                    StringComparison.OrdinalIgnoreCase)))
            {
                cultures.Insert(0, defaultCulture);
            }

            options.SetDefaultCulture(defaultCulture.Name);
            options.SupportedCultures = [.. cultures];
            options.SupportedUICultures = [.. cultures];
            options.FallBackToParentCultures = true;
            options.FallBackToParentUICultures = true;
            // 自定义协商优先：Content-Language（下划线兼容）→ Accept-Language → ?lang= → 默认语言
            options.RequestCultureProviders.Insert(0, new LanguageHeaderRequestCultureProvider());
        });
    }

    /// <summary>业务敏感词规则快照（单例缓存；规则写在管理端完成后立即失效）。</summary>
    public static IServiceCollection AddMudAdminSensitiveTerms(this IServiceCollection services)
    {
        services.AddSingleton<SensitiveTermRuleCache>();
        services.AddSingleton<ISensitiveTermRuleSetProvider>(static provider =>
            provider.GetRequiredService<SensitiveTermRuleCache>());
        services.AddSingleton<SensitiveTermMatcherSelector>();
        services.AddSingleton<SensitiveTermRequestRewriter>();
        services.AddSingleton<SensitiveTermResponseRewriter>();
        // AI 对话内容掩码用真实实现覆盖 Ai 适配器的直通默认（SSE 流式在客户端内增量掩码）
        services.Replace(ServiceDescriptor.Singleton<IAiContentMasker, SensitiveTermAiContentMasker>());
        return services;
    }

    /// <summary>业务敏感词双向脱敏（第 16 级）：位于 OperLog 内侧、ApiCrypto/响应压缩外侧</summary>
    public static IApplicationBuilder UseMudAdminSensitiveTerms(this IApplicationBuilder app)
        => app.UseMiddleware<SensitiveTermMiddleware>();

    /// <summary>XSS 过滤（第 7 级）：必须在模型绑定前</summary>
    public static IApplicationBuilder UseMudAdminXss(this IApplicationBuilder app)
        => app.UseMiddleware<XssMiddleware>();

    /// <summary>clientid 一致性 + 客户端策略（第 11 级）：必须在认证之后、授权之前</summary>
    public static IApplicationBuilder UseMudAdminClientIdCheck(this IApplicationBuilder app)
        => app.UseMiddleware<ClientIdCheckMiddleware>();

    /// <summary>接口限流（第 13 级）：必须在授权之后（需要登录用户）</summary>
    public static IApplicationBuilder UseMudAdminRateLimit(this IApplicationBuilder app)
        => app.UseMiddleware<RateLimitMiddleware>();
}
