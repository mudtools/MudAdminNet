using RuoYi.Api.Contracts.Scheduling;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Quartz;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// DAG 工作流任务-模拟支付宝账单（对应源端 AlipayBillTask，@JobExecutor(name = "alipayBillTask")）：
/// 读取 wfContext.settlementDate（"sysdate" → 当前时间），生成支付宝账单写入上下文 alipay 键，
/// 并把更新后的上下文持久化回 JobDataMap（供后续 summaryBillTask 汇总）。
/// </summary>
[JobExecutor("alipayBillTask", Group = "ruoyi", Description = "DAG工作流任务-模拟支付宝账单")]
public sealed class AlipayBillTask(ILogger<AlipayBillTask> logger, IJobRetryPolicy retryPolicy)
    : RuoYiJob(logger, retryPolicy)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var wfContext = ParseWfContext(context);
        var settlementDate = ResolveSettlementDate(wfContext);
        var bill = new BillDto(23456789L, "alipay", settlementDate, 2345.67m);
        wfContext["alipay"] = JsonSerializer.Serialize(bill);

        await UpdatePersistedWfContextAsync(context, wfContext, ct);
        Logger.LogInformation("上下文: {Context}", SerializeWfContext(wfContext));
        return JobExecutionResult.Success($"支付宝账单生成：{JsonSerializer.Serialize(bill)}");
    }

    /// <summary>清算日期：上下文缺失或为 "sysdate" 时取当前时间（对应源 DateUtils.now()）</summary>
    private static string ResolveSettlementDate(Dictionary<string, string?> wfContext)
    {
        var raw = wfContext.GetValueOrDefault("settlementDate");
        return string.IsNullOrEmpty(raw) || raw == "sysdate" ? DateUtils.Format(DateTime.Now) : raw;
    }
}