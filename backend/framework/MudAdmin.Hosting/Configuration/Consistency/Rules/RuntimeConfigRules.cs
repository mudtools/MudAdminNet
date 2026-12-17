using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// 运行时基础设施一致性：消息/Redis、时区、读写分离、种子补种、限流缩放与操作日志采集容量。
/// </summary>
internal sealed class RuntimeConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        // 推送：先装后启的顺序提示（Redis 未就绪时 SSE 会降级为本节点投递）
        if (context.GetValue("Message:Enabled", false)
            && string.IsNullOrWhiteSpace(context.Get("Redis:Configuration")))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Message:Enabled=true 但 Redis:Configuration 为空：推送将降级为本节点投递，请先完成安装向导或注入缓存连接"));
        }
        // 时区：非法 IANA 标识会静默回退 UTC，导致导出与 Cron 解释偏移
        var timeZone = context.Get("Display:TimeZone");
        if (!string.IsNullOrWhiteSpace(timeZone)
            && !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Display:TimeZone={timeZone} 不是本机可识别的时区标识，已回退 UTC（导出与 Cron 解释将偏移）"));
        }
        // 读写分离：配了从库串却没开开关（或反之）→ 读写分离静默不生效
        var slaveConnection = context.Get("FreeSql:SlaveConnectionString");
        var slaveEnabled = context.GetValue("FreeSql:SlaveEnabled", false);
        if (!string.IsNullOrWhiteSpace(slaveConnection) && !slaveEnabled)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "FreeSql:SlaveConnectionString 已配置但 FreeSql:SlaveEnabled=false：读写分离不生效，读流量仍走主库"));
        }
        else if (slaveEnabled && string.IsNullOrWhiteSpace(slaveConnection))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "FreeSql:SlaveEnabled=true 但 FreeSql:SlaveConnectionString 为空：从库不会被创建，读流量仍走主库"));
        }
        // 种子补种：关闭后菜单/字典变更不落库，容易被误判为"功能没上线"
        if (!context.GetValue("Seeds:AutoSync", true))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Seeds:AutoSync=false：新增菜单/字典/参数不会自动落库（仅安装期种子生效），确认这是刻意为之"));
        }
        // 限流缩放：越界会把所有端点压到 0 或放到无穷（等于关闭防护）
        var scalePercent = context.GetValue("RateLimit:ScalePercent", 100);
        if (scalePercent is < 1 or > 1000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"RateLimit:ScalePercent={scalePercent} 越界（允许 1-1000）：100=原样，200=放宽一倍，50=收紧一半"));
        }
        // 操作日志采集容量：超过列宽（2000）的配置必然被截断，等于无效配置
        var operLog = new OperLogOptions();
        var maxParamChars = context.GetValue("Logs:OperLog:MaxParamChars", operLog.MaxParamChars);
        var maxResultChars = context.GetValue("Logs:OperLog:MaxResultChars", operLog.MaxResultChars);
        var maxFailureResultChars = context.GetValue("Logs:OperLog:MaxFailureResultChars",
            operLog.MaxFailureResultChars);
        if (maxParamChars > 2000 || maxFailureResultChars > 2000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                $"Logs:OperLog:MaxParamChars({maxParamChars})/MaxFailureResultChars({maxFailureResultChars}) 超过 sys_oper_log 列宽 2000，超长部分会被截断丢弃"));
        }

        if (maxResultChars > maxParamChars)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Logs:OperLog:MaxResultChars({maxResultChars}) 大于 MaxParamChars({maxParamChars})：响应体采集上限高于请求体，确认这是刻意配置"));
        }

        return issues;
    }
}
