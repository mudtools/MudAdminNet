using RuoYi.Api.Contracts.Scheduling;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Quartz;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// DAG 工作流任务-模拟微信账单（对应源端 WechatBillTask，@JobExecutor(name = "wechatBillTask")）：
/// 读取 wfContext.settlementDate，生成微信账单写入上下文 wechat 键，并持久化回 JobDataMap。
/// </summary>
[JobExecutor("wechatBillTask", Group = "ruoyi", Description = "DAG工作流任务-模拟微信账单")]
public sealed class WechatBillTask(ILogger<WechatBillTask> logger, IJobRetryPolicy retryPolicy)
    : RuoYiJob(logger, retryPolicy)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var wfContext = ParseWfContext(context);
        var raw = wfContext.GetValueOrDefault("settlementDate");
        var settlementDate = string.IsNullOrEmpty(raw) || raw == "sysdate"
            ? DateUtils.Format(DateTime.Now)
            : raw;
        var bill = new BillDto(123456789L, "wechat", settlementDate, 1234.56m);
        wfContext["wechat"] = JsonSerializer.Serialize(bill);

        await UpdatePersistedWfContextAsync(context, wfContext, ct);
        Logger.LogInformation("上下文: {Context}", SerializeWfContext(wfContext));
        return JobExecutionResult.Success($"微信账单生成：{JsonSerializer.Serialize(bill)}");
    }
}