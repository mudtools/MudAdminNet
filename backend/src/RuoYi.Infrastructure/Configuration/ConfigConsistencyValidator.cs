using Microsoft.Extensions.Configuration;

namespace RuoYi.Infrastructure.Configuration;

/// <summary>配置自检问题级别</summary>
public enum ConfigIssueLevel
{
    /// <summary>可启动但存在风险（记录告警，不阻断）</summary>
    Warning,

    /// <summary>必然导致故障或安全失效（拒绝启动）</summary>
    Error,
}

/// <summary>单条配置自检问题</summary>
/// <param name="Level">级别</param>
/// <param name="Message">中文说明（含键名与整改方式）</param>
public sealed record ConfigIssue(ConfigIssueLevel Level, string Message);

/// <summary>
/// 配置一致性启动自检（纯函数，零依赖 DI）：
/// 把"要等到运行期才爆炸"的组合配置提前到启动期暴露，遵循与 <c>SecretGovernance</c> 相同的
/// "宁可起不来也不静默失效"取向。故意只做跨键一致性判断，不重复各 Options 类的取值范围校验。
/// </summary>
public static class ConfigConsistencyValidator
{
    /// <summary>收集全部问题（空集合表示通过）；纯函数便于单测</summary>
    public static IReadOnlyList<ConfigIssue> FindIssues(IConfiguration configuration, string environmentName)
    {
        var issues = new List<ConfigIssue>();

        // 1) 验证码：开关打开但渲染参数非法 → 生成器无法给出可校验的算式
        var captchaEnabled = configuration.GetValue("Auth:CaptchaEnabled", false);
        if (captchaEnabled)
        {
            var numberLength = configuration.GetValue("Captcha:NumberLength", 2);
            var charLength = configuration.GetValue("Captcha:CharLength", 4);
            if (numberLength is < 1 or > 3)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    $"Auth:CaptchaEnabled=true 但 Captcha:NumberLength={numberLength} 非法（允许 1-3）"));
            }

            if (charLength < 1)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    $"Auth:CaptchaEnabled=true 但 Captcha:CharLength={charLength} 非法（必须为正整数）"));
            }
        }

        // 2) 令牌：refresh 短于 access 时，刷新必然在 access 失效后立刻失败
        var accessExpires = configuration.GetValue<long?>("Auth:AccessTokenExpiresSeconds");
        var refreshExpires = configuration.GetValue<long?>("Auth:RefreshTokenExpiresSeconds");
        if (accessExpires is > 0 && refreshExpires is > 0 && refreshExpires < accessExpires)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Auth:RefreshTokenExpiresSeconds({refreshExpires}) 小于 Auth:AccessTokenExpiresSeconds({accessExpires})：刷新令牌会先于访问令牌失效"));
        }

        // 3) CORS：任意来源 + 允许凭证 = 反射任意 Origin；仅 Development 可接受
        var allowAnyOrigin = configuration.GetValue("Cors:AllowAnyOrigin", false);
        var allowCredentials = configuration.GetValue("Cors:AllowCredentials", false);
        if (allowAnyOrigin && allowCredentials
            && !string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Cors:AllowAnyOrigin=true 且 AllowCredentials=true 等价反射任意 Origin（仅限开发环境），生产请改为 AllowedOrigins 白名单"));
        }

        // 4) 推送：先装后启的顺序提示（Redis 未就绪时 SSE 会降级为本节点投递）
        if (configuration.GetValue("Message:Enabled", false)
            && string.IsNullOrWhiteSpace(configuration["Redis:Configuration"]))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Message:Enabled=true 但 Redis:Configuration 为空：推送将降级为本节点投递，请先完成安装向导或注入缓存连接"));
        }

        // 5) 调度：AdoJobStore 无连接串时，故障会推迟到调度器初始化（启动未完成即崩）
        if (configuration.GetValue("Scheduling:UseAdoStore", false)
            && string.IsNullOrWhiteSpace(configuration["Scheduling:ConnectionString"]))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Scheduling:UseAdoStore=true 但 Scheduling:ConnectionString 为空（AdoJobStore 需要独立连接串）"));
        }

        if (configuration.GetValue("Scheduling:Broadcast:Transport", "InProcess") is var transport
            && string.Equals(transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(configuration["Scheduling:Broadcast:HostName"]))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Scheduling:Broadcast:Transport=RabbitMQ 但 HostName 为空（广播将无法建立连接）"));
        }

        // 6) 时区：非法 IANA 标识会静默回退 UTC，导致导出与 Cron 解释偏移
        var timeZone = configuration["Display:TimeZone"];
        if (!string.IsNullOrWhiteSpace(timeZone)
            && !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Display:TimeZone={timeZone} 不是本机可识别的时区标识，已回退 UTC（导出与 Cron 解释将偏移）"));
        }

        return issues;
    }

    /// <summary>存在 Error 级问题时抛异常；Warning 经 <paramref name="warn"/> 输出后继续启动</summary>
    public static void ValidateOrThrow(IConfiguration configuration, string environmentName,
        Action<string>? warn = null)
    {
        var issues = FindIssues(configuration, environmentName);
        if (issues.Count == 0)
        {
            return;
        }

        foreach (var issue in issues.Where(issue => issue.Level == ConfigIssueLevel.Warning))
        {
            warn?.Invoke(issue.Message);
        }

        var errors = issues.Where(issue => issue.Level == ConfigIssueLevel.Error).Select(issue => issue.Message).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"配置一致性自检失败（环境 {environmentName}）：{string.Join("；", errors)}。");
        }
    }
}
