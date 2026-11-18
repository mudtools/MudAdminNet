using RuoYi.Api.Contracts.Scheduling;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Quartz;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// DAG 工作流任务-模拟汇总账单（对应源端 SummaryBillTask，@JobExecutor(name = "summaryBillTask")）：
/// 从 wfContext 读取 wechat/alipay 账单金额并相加，输出总金额（源端依赖前序节点写入的上下文）。
/// </summary>
[JobExecutor("summaryBillTask", Group = "ruoyi", Description = "DAG工作流任务-模拟汇总账单")]
public sealed class SummaryBillTask(ILogger<SummaryBillTask> logger, IJobRetryPolicy retryPolicy)
    : RuoYiJob(logger, retryPolicy)
{
    protected override Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var wfContext = ParseWfContext(context);

        var wechatAmount = ParseBillAmount(wfContext, "wechat");
        var alipayAmount = ParseBillAmount(wfContext, "alipay");
        var totalAmount = wechatAmount + alipayAmount;

        Logger.LogInformation("总金额: {TotalAmount}", totalAmount);
        return Task.FromResult(JobExecutionResult.Success($"汇总账单金额：{totalAmount}"));
    }

    private static decimal ParseBillAmount(Dictionary<string, string?> wfContext, string key)
    {
        if (!wfContext.TryGetValue(key, out var billJson) || string.IsNullOrWhiteSpace(billJson))
        {
            return 0m;
        }

        try
        {
            return JsonSerializer.Deserialize<BillDto>(billJson)?.BillAmount ?? 0m;
        }
        catch (JsonException ex)
        {
            throw new JobExecutionException($"wfContext.{key} 中的账单 JSON 非法：{billJson}", ex);
        }
    }
}