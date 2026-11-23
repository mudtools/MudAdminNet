using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Captcha;

/// <summary>验证码装配扩展（图片验证码 GET /auth/code 配置注册）</summary>
public static class CaptchaExtensions
{
    public static IServiceCollection AddMudAdminCaptcha(this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        if (configuration is not null)
        {
            services.Configure<CaptchaOptions>(configuration.GetSection("Captcha"));
        }
        else
        {
            services.AddOptions<CaptchaOptions>();
        }
        return services;
    }
}