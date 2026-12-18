using System.Text;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// 认证与跨域配置一致性：验证码候选空间、令牌有效期次序、JWT 签名密钥、CORS 凭证与白名单。
/// </summary>
internal sealed class AuthConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        // 验证码：开关打开但渲染参数非法 → 生成器无法给出可校验的算式；候选空间过小等于形同虚设
        // 只看显式声明：宿主 appsettings 已固定 Auth:CaptchaEnabled=true；未声明时按关闭处理，避免无配置用例被误报
        var captchaEnabled = context.GetValue("Auth:CaptchaEnabled", false);
        if (captchaEnabled)
        {
            var captchaDefaults = new CaptchaOptions();
            var captchaType = context.GetValue("Captcha:Type", captchaDefaults.Type) ?? captchaDefaults.Type;
            var numberLength = context.GetValue("Captcha:NumberLength", captchaDefaults.NumberLength);
            var charLength = context.GetValue("Captcha:CharLength", captchaDefaults.CharLength);
            var math = string.Equals(captchaType, "math", StringComparison.OrdinalIgnoreCase);
            if (math)
            {
                if (numberLength is < 1 or > 3)
                {
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                        $"Auth:CaptchaEnabled=true 但 Captcha:NumberLength={numberLength} 非法（允许 1-3）"));
                }
                else if (numberLength < 2)
                {
                    // 1 位数 × 三种运算符：候选答案只有几十个，可被枚举
                    var level = HostEnvironmentNames.IsDevelopmentLike(context.EnvironmentName)
                        ? ConfigIssueLevel.Warning
                        : ConfigIssueLevel.Error;
                    issues.Add(new ConfigIssue(level,
                        "Captcha:NumberLength=1 的算式候选空间过小（答案可枚举），生产请改为 ≥2 或改用 Type=char"));
                }
            }
            else if (charLength < 4)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    $"Captcha:CharLength={charLength} 过短（type={captchaType}，至少 4 位才有足够候选空间）"));
            }
        }
        // 令牌：refresh 短于 access 时，刷新必然在 access 失效后立刻失败
        // 未显式配置时取 AuthOptions 默认值（与运行期绑定一致），避免"只覆盖其中一个键"漏检
        var authDefaults = new AuthOptions();
        var accessExpires = context.GetValueOrNull<long>("Auth:AccessTokenExpiresSeconds")
                            ?? authDefaults.AccessTokenExpiresSeconds;
        var refreshExpires = context.GetValueOrNull<long>("Auth:RefreshTokenExpiresSeconds")
                             ?? authDefaults.RefreshTokenExpiresSeconds;
        if (accessExpires > 0 && refreshExpires > 0 && refreshExpires < accessExpires)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Auth:RefreshTokenExpiresSeconds({refreshExpires}) 小于 Auth:AccessTokenExpiresSeconds({accessExpires})：刷新令牌会先于访问令牌失效"));
        }
        // JWT 签名密钥（仅 Api 需要：执行端不签发/校验令牌）。
        //      未安装（无数据库连接串，尚未完成安装向导）时允许缺失：认证装配对缺失密钥降级为进程内占位密钥，
        //      安装向导生成密钥前必须先能进入 /install/*，故未安装态不报；已安装却缺失 → 必然无法签发/校验令牌
        //      （登录全失效），拒绝启动。
        if (string.Equals(context.HostRole, "api", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(context.Get("FreeSql:ConnectionString"))
            && Encoding.UTF8.GetByteCount(context.Get("Jwt:IssuerSigningKey") ?? string.Empty) < 32)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Jwt:IssuerSigningKey 缺失或长度不足 32 字节，但已配置数据库连接（视为已安装）：" +
                "无法签发/校验令牌，请通过 Jwt__IssuerSigningKey 注入或经安装向导生成"));
        }
        // CORS：任意来源 + 允许凭证 = 反射任意 Origin；仅 Development/Local 可接受
        var allowAnyOrigin = context.GetValue("Cors:AllowAnyOrigin", false);
        var allowCredentials = context.GetValue("Cors:AllowCredentials", false);
        if (allowAnyOrigin && allowCredentials
            && !HostEnvironmentNames.IsDevelopmentLike(context.EnvironmentName))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Cors:AllowAnyOrigin=true 且 AllowCredentials=true 等价反射任意 Origin（仅限开发环境），" +
                "生产请配置 AllowedOrigins 白名单并置 AllowCredentials=false；" +
                "应急可用环境变量 Cors__AllowAnyOrigin=false 覆盖，或 Cors__Enabled=false 临时关闭跨域"));
        }

        // AllowAnyOrigin=true 时 AllowedOrigins 白名单被完全忽略——配了等于没配，提示收敛
        if (allowAnyOrigin
            && context.GetSection("Cors:AllowedOrigins").GetChildren().Any())
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Cors:AllowAnyOrigin=true 时 Cors:AllowedOrigins 白名单被忽略（反射任意来源）：确认是刻意配置，否则置 AllowAnyOrigin=false 收敛为白名单"));
        }

        return issues;
    }
}
