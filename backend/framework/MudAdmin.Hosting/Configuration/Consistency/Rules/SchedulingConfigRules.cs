using System.Net;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// 调度与设备消息一致性：AdoJobStore 连接、集群 SQLite 限制、RabbitMQ 广播、MQTT 与短信账号。
/// </summary>
internal sealed class SchedulingConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        // 调度：AdoJobStore 无连接串时，故障会推迟到调度器初始化（启动未完成即崩）；
        //    Scheduling:ConnectionString 留空时调度与业务同库，回落 FreeSql:ConnectionString。
        //    开发态未完成安装（两个连接串都为空）允许启动以进入安装向导，此时调度自动回退 RAMJobStore。
        if (context.GetValue("Scheduling:UseAdoStore", false)
            && string.IsNullOrWhiteSpace(context.Get("Scheduling:ConnectionString"))
            && string.IsNullOrWhiteSpace(context.Get("FreeSql:ConnectionString")))
        {
            var level = HostEnvironmentNames.IsDevelopmentLike(context.EnvironmentName)
                ? ConfigIssueLevel.Warning
                : ConfigIssueLevel.Error;
            issues.Add(new ConfigIssue(level,
                "Scheduling:UseAdoStore=true 但 Scheduling:ConnectionString 与 FreeSql:ConnectionString 均为空（开发态将回退 RAMJobStore；生产必须配置调度/业务连接串）"));
        }

        if (context.GetValue("Scheduling:UseAdoStore", false)
            && context.GetValue("Scheduling:EnableClustering", true))
        {
            // provider 解析与 SchedulingAdoStore.Resolve 一致：调度库连接串存在时用 AdoProvider，否则回落业务库 provider
            var adoProvider = !string.IsNullOrWhiteSpace(context.Get("Scheduling:ConnectionString"))
                ? context.Get("Scheduling:AdoProvider")
                : context.Get("FreeSql:Provider");
            if (string.Equals(adoProvider, "sqlite", StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                    "Scheduling:EnableClustering=true 但 AdoJobStore 使用 SQLite（Quartz 禁止 SQLite 集群模式）：已按单机调度启动，多实例请改用 MySQL/PostgreSQL"));
            }
        }

        // 合并执行端（声明 SchedulingAi 切片节的宿主）：两切片 JobStore 模式必须同值。
        // 不一致时 Job 切片落 AdoJobStore 而 Ai 切片只在内存里，管理端镜像读不到 Ai 触发器，
        // 调度中心把 AI 任务降级展示为「仅手动」且触发/暂停不生效，AI 任务调度随执行端重启丢失。
        if (context.GetSection("SchedulingAi").Exists())
        {
            var jobAdo = context.GetValue("Scheduling:UseAdoStore", false);
            var aiAdo = context.GetValue("SchedulingAi:UseAdoStore", false);
            if (jobAdo != aiAdo)
            {
                var level = HostEnvironmentNames.IsDevelopmentLike(context.EnvironmentName)
                    ? ConfigIssueLevel.Warning
                    : ConfigIssueLevel.Error;
                issues.Add(new ConfigIssue(level,
                    $"SchedulingAi:UseAdoStore={aiAdo} 与 Scheduling:UseAdoStore={jobAdo} 不一致：合并执行端两个切片的 JobStore 模式必须同值，请显式声明 SchedulingAi:UseAdoStore（连接串缺失时自动回落 RAMJobStore）"));
            }
        }

        if (context.GetValue("Scheduling:Broadcast:Transport", "InProcess") is var transport
            && string.Equals(transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase))
        {
            var broadcastHost = context.Get("Scheduling:Broadcast:HostName");
            if (string.IsNullOrWhiteSpace(broadcastHost))
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    "Scheduling:Broadcast:Transport=RabbitMQ 但 HostName 为空：广播无法建立连接，请注入 Scheduling__Broadcast__HostName"));
            }
            else if (string.Equals(broadcastHost, "localhost", StringComparison.OrdinalIgnoreCase)
                     || (IPAddress.TryParse(broadcastHost, out var broadcastIp) && IPAddress.IsLoopback(broadcastIp)))
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    $"Scheduling:Broadcast:Transport=RabbitMQ 但 HostName={broadcastHost} 是回环地址：多实例部署下各节点连自己的本机 broker，广播必然失效"));
            }
            else if (string.Equals(context.Get("Scheduling:Broadcast:UserName") ?? "guest", "guest", StringComparison.Ordinal)
                     || string.Equals(context.Get("Scheduling:Broadcast:Password") ?? "guest", "guest", StringComparison.Ordinal))
            {
                // 键缺省即类默认 guest：RabbitMQ 默认禁止 guest 远程访问，配了 RabbitMQ 却没改凭据大概率连不上或裸奔
                issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                    "Scheduling:Broadcast:Transport=RabbitMQ 但仍使用 guest 默认凭据（RabbitMQ 默认禁止 guest 远程访问）：生产请注入 Scheduling__Broadcast__UserName/Password"));
            }
        }
        // MQTT：开开关必须给 broker；关了却声明订阅属"以为在收"的静默失效
        var mqttEnabled = context.GetValue("Mqtt:Enabled", false);
        var mqttHost = context.Get("Mqtt:Host");
        if (mqttEnabled && string.IsNullOrWhiteSpace(mqttHost))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Mqtt:Enabled=true 但 Mqtt:Host 为空：请注入 Mqtt__Host（不再默认连本机 127.0.0.1）"));
        }
        else if (!mqttEnabled
                 && context.GetSection("Mqtt:Subscriptions").GetChildren().Any())
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Mqtt:Enabled=false 但已声明 Mqtt:Subscriptions：订阅不会生效（设备注册等主题收不到消息），确认是刻意关闭"));
        }
        // 短信：开开关却没有一套可用账号 → 验证码/通知静默退回日志实现
        if (context.GetValue("Sms:Enabled", false))
        {
            var smsOptions = new SmsOptions();
            context.GetSection(SmsOptions.SectionName).Bind(smsOptions);
            if (smsOptions.ResolveDefaultConfig() is null)
            {
                issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                    "Sms:Enabled=true 但没有任何可用短信配置（缺 AccessKeyId/Secret/SignName/TemplateCode）：" +
                    "请由部署注入 Sms__Configs__<key>__*，否则短信会静默退回日志实现"));
            }
        }

        return issues;
    }
}
