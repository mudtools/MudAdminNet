using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// 部署形态画像、本地对象存储根目录与宿主角色/ManageOnly 同键反义。
/// </summary>
internal sealed class DeploymentConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        issues.AddRange(EvaluateProfileIssues(context));
        // 本地对象存储根目录：Api 与执行端必须解析到同一物理目录。
        //     相对路径按各自宿主内容根解析；部署目录分叉时会静默指向不同磁盘目录，
        //     知识索引 Job 读不到 Api 上传的原文件（只在真正使用本地磁盘存储时才会发生）。
        var ossRootPath = context.Get("Oss:RootPath");
        if (!string.IsNullOrWhiteSpace(ossRootPath) && !Path.IsPathRooted(ossRootPath))
        {
            var cluster = string.Equals(
                context.GetValue($"{DeploymentOptions.SectionName}:Profile", DeploymentOptions.SingleProfile),
                DeploymentOptions.Cluster, StringComparison.OrdinalIgnoreCase);
            var crossDirectory = ossRootPath.Replace('\\', '/').Contains("..", StringComparison.Ordinal);
            if (cluster)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                    $"Oss:RootPath={ossRootPath} 为相对路径：集群多实例无法共享本地磁盘，" +
                    "若使用本地存储请注入相同的绝对共享路径（Oss__RootPath），或改用 S3"));
            }
            else if (!HostEnvironmentNames.IsDevelopmentLike(context.EnvironmentName) && crossDirectory)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                    $"Oss:RootPath={ossRootPath} 是跨目录相对路径，会按各宿主内容根解析：" +
                    "Api 与 JobWorker 部署目录不同时会指向不同磁盘目录，知识索引将读不到原文件；" +
                    "分目录部署请注入相同的绝对路径（Oss__RootPath），或改用 S3"));
            }
        }

        // 宿主角色与 Scheduling:ManageOnly 同键反义（最易配反）：按宿主显式校验
        var hostManageOnly = context.GetValue("Scheduling:ManageOnly", false);
        if (string.Equals(context.HostRole, "api", StringComparison.OrdinalIgnoreCase)
            && !hostManageOnly
            && !string.Equals(context.GetValue("Deployment:Profile", DeploymentOptions.SingleProfile),
                DeploymentOptions.ApiOnly, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Api 宿主 Scheduling:ManageOnly=false 且 Deployment:Profile≠ApiOnly：管理端将自行创建触发器，与 JobWorker 双跑（重复触发）；单进程部署应显式置 Profile=ApiOnly"));
        }
        else if (string.Equals(context.HostRole, "worker", StringComparison.OrdinalIgnoreCase) && hostManageOnly)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "JobWorker 宿主 Scheduling:ManageOnly=true：执行端不会创建触发器，所有定时任务停摆；执行端应保持 false"));
        }

        return issues;
    }

    /// <summary>按 <c>Deployment:Profile</c> 追加形态一致性规则</summary>
    private static IEnumerable<ConfigIssue> EvaluateProfileIssues(ConfigCheckContext context)
    {
        var profile = context.GetValue($"{DeploymentOptions.SectionName}:Profile", DeploymentOptions.SingleProfile);
        if (!DeploymentOptions.IsKnownProfile(profile))
        {
            yield return new ConfigIssue(ConfigIssueLevel.Warning,
                $"Deployment:Profile={profile} 不是已知形态（Single/ApiOnly/Cluster/Demo），已按 Single 处理");
            yield break;
        }

        var manageOnly = context.GetValue("Scheduling:ManageOnly", false);

        if (string.Equals(profile, DeploymentOptions.ApiOnly, StringComparison.OrdinalIgnoreCase))
        {
            if (!manageOnly)
            {
                yield return new ConfigIssue(ConfigIssueLevel.Warning,
                    "Deployment:Profile=ApiOnly 但 Scheduling:ManageOnly=false：Api 会自行创建触发器并执行任务");
            }

            yield return new ConfigIssue(ConfigIssueLevel.Warning,
                "Deployment:Profile=ApiOnly：无执行端，工作流定时事件、调度日志清理等后台能力不会运行");
            yield break;
        }

        if (string.Equals(profile, DeploymentOptions.Cluster, StringComparison.OrdinalIgnoreCase))
        {
            var missing = new List<string>();
            if (!context.GetValue("Scheduling:UseAdoStore", false))
            {
                missing.Add("Scheduling:UseAdoStore=true");
            }

            if (!string.Equals(context.GetValue("Scheduling:InstanceRegistry", "Single"), "Redis",
                    StringComparison.OrdinalIgnoreCase))
            {
                missing.Add("Scheduling:InstanceRegistry=Redis");
            }

            if (!string.Equals(context.GetValue("Scheduling:Broadcast:Transport", "InProcess"), "RabbitMQ",
                    StringComparison.OrdinalIgnoreCase))
            {
                missing.Add("Scheduling:Broadcast:Transport=RabbitMQ");
            }

            if (missing.Count > 0)
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    "Deployment:Profile=Cluster 但多实例调度三键未就绪（会导致重复触发/分片不全）：" +
                    string.Join("、", missing));
            }

            if (!HostEnvironmentNames.IsDevelopmentLike(context.EnvironmentName)
                && !context.GetSection(WebOptions.SectionName)
                    .GetSection(nameof(WebOptions.KnownProxies))
                    .GetChildren()
                    .Any())
            {
                yield return new ConfigIssue(ConfigIssueLevel.Warning,
                    "Deployment:Profile=Cluster 且 Web:KnownProxies 为空：经网关部署时登录日志/限流会按网关 IP 聚合");
            }

            yield break;
        }

        if (string.Equals(profile, DeploymentOptions.DemoProfile, StringComparison.OrdinalIgnoreCase))
        {
            // 公网暴露面：验证码与限流是共享账号的第一道闸门，关闭任一等于裸奔
            if (!context.GetValue("Auth:CaptchaEnabled", true))
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    "Deployment:Profile=Demo 但 Auth:CaptchaEnabled=false：公网演示站点必须开启登录验证码，请注入 Auth__CaptchaEnabled=true");
            }

            if (!context.GetValue("RateLimit:Enabled", true))
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    "Deployment:Profile=Demo 但 RateLimit:Enabled=false：公网演示站点必须开启端点限流，请注入 RateLimit__Enabled=true");
            }

            // 共享账号凭据公开，验证码是第一道闸门：默认 1 位数算式候选答案可枚举，
            // Demo 必须显式抬高候选空间（与通用规则无关，画像内直接断言，避免依赖环境名判断）
            var demoCaptcha = new CaptchaOptions();
            var demoCaptchaType = context.GetValue("Captcha:Type", demoCaptcha.Type) ?? demoCaptcha.Type;
            var demoNumberLength = context.GetValue("Captcha:NumberLength", demoCaptcha.NumberLength);
            var demoCharLength = context.GetValue("Captcha:CharLength", demoCaptcha.CharLength);
            if (string.Equals(demoCaptchaType, "math", StringComparison.OrdinalIgnoreCase)
                && demoNumberLength < 2)
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    $"Deployment:Profile=Demo 且 Captcha:Type=math 但 Captcha:NumberLength={demoNumberLength}：" +
                    "个位数算式候选答案可枚举，请注入 Captcha__NumberLength=2（或改用 Type=char 且 CharLength≥4）");
            }
            else if (!string.Equals(demoCaptchaType, "math", StringComparison.OrdinalIgnoreCase)
                && demoCharLength < 4)
            {
                yield return new ConfigIssue(ConfigIssueLevel.Error,
                    $"Deployment:Profile=Demo 且 Captcha:Type={demoCaptchaType} 但 Captcha:CharLength={demoCharLength}：" +
                    "字符验证码至少 4 位才有足够候选空间，请注入 Captcha__CharLength=4");
            }

            if (!HostEnvironmentNames.IsDevelopmentLike(context.EnvironmentName)
                && !context.GetSection(WebOptions.SectionName)
                    .GetSection(nameof(WebOptions.KnownProxies))
                    .GetChildren()
                    .Any())
            {
                yield return new ConfigIssue(ConfigIssueLevel.Warning,
                    "Deployment:Profile=Demo 且 Web:KnownProxies 为空：经网关部署时登录日志/限流会按网关 IP 聚合");
            }

            yield return new ConfigIssue(ConfigIssueLevel.Warning,
                "Deployment:Profile=Demo：公网演示站点应独立部署实例与数据库，禁止与内部环境共用同一库；" +
                "共享账号仅可访问白名单能力，运行期由 DemoSiteGuardHostedService 断言授权未越界");

            yield break;
        }

        // Single：任务清单已上移 Shared 的 SchedulingSlices，本端是否执行只由 ManageOnly 决定
    }
}
