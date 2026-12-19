using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Platform.Scheduling.Ai;

/// <summary>
/// 自定义任务变更差异计算：字段差异清单与触发计划解释收敛为单一来源，
/// 供 AI 预检与变更卡片复用同一判据，避免两处各写一份后漂移。
/// </summary>
public sealed class SchedulingChangeDiffer(ISchedulePlanExplainer planExplainer, TimeProvider timeProvider)
{
    /// <summary>相对当前定义的变更字段（新建返回「新增任务」，供卡片标题与摘要使用）</summary>
    public static List<string> PlanChangedFields(CustomJobBo body, CustomJobVo? current)
    {
        if (current is null)
        {
            return ["新增任务"];
        }

        var changed = new List<string>();
        if (!string.Equals((body.JobName ?? string.Empty).Trim(), current.JobName, StringComparison.Ordinal))
        {
            changed.Add("任务名称");
        }

        if (!string.Equals(CustomJobTriggerTypes.Normalize(body.TriggerType ?? current.TriggerType),
                current.TriggerType, StringComparison.Ordinal))
        {
            changed.Add("触发方式");
        }

        if (!string.Equals(body.CronExpression, current.CronExpression, StringComparison.Ordinal))
        {
            changed.Add("Cron 表达式");
        }

        if (body.IntervalSeconds != current.IntervalSeconds)
        {
            changed.Add("固定间隔");
        }

        if (!string.Equals(body.JobParams, current.JobParams, StringComparison.Ordinal))
        {
            changed.Add("执行参数");
        }

        if (body.MaxRetryTimes != current.MaxRetryTimes)
        {
            changed.Add("最大重试次数");
        }

        if (body.RetryInterval != current.RetryInterval)
        {
            changed.Add("重试间隔");
        }

        if (body.Paused != current.Paused)
        {
            changed.Add("启用状态");
        }

        return changed;
    }

    /// <summary>按当前时间解释触发计划（未来 3 次触发时刻）</summary>
    public SchedulePlanExplanationDto ExplainPlan(CustomJobBo body)
        => planExplainer.Explain(CustomJobTriggerTypes.Normalize(body.TriggerType), body.CronExpression,
            body.IntervalSeconds, 3, timeProvider.GetUtcNow().UtcDateTime);
}
