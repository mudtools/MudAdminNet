using System.Text.Json;


using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// DAG 工作流任务-模拟支付宝账单（对应源端 AlipayBillTask，@JobExecutor(name = "alipayBillTask")）：
/// 读取 wfContext.settlementDate（"sysdate" → 当前时间），生成支付宝账单写入上下文 alipay 键，
/// 并把更新后的上下文持久化回 JobDataMap（供后续 summaryBillTask 汇总）。
/// </summary>
[JobExecutor("alipayBillTask", Group = SchedulingConstants.DemoGroup, Description = "DAG工作流任务-模拟支付宝账单")]
public sealed partial class AlipayBillTask(ILogger<AlipayBillTask> logger, IJobRetryPolicy retryPolicy, IJobLogWriter jobLogWriter)
    : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var wfContext = ParseWfContext(context);
        var settlementDate = ResolveSettlementDate(wfContext);
        var bill = new BillDto(23456789L, "alipay", settlementDate, 2345.67m);
        wfContext["alipay"] = JsonSerializer.Serialize(bill, JsonOptions);

        await UpdatePersistedWfContextAsync(context, wfContext, ct);
        if (Logger.IsEnabled(LogLevel.Information))
        {
            var contextText = SerializeWfContext(wfContext);
            Log.LogInformation1(Logger, contextText);
        }
        return JobExecutionResult.Success($"支付宝账单生成：{JsonSerializer.Serialize(bill, JsonOptions)}");
    }

    /// <summary>清算日期：上下文缺失或为 "sysdate" 时取当前时间（对应源 DateUtils.now()）</summary>
    private static string ResolveSettlementDate(Dictionary<string, string?> wfContext)
    {
        var raw = wfContext.GetValueOrDefault("settlementDate");
        return string.IsNullOrEmpty(raw) || raw == "sysdate" ? DateUtils.Format(DateTime.UtcNow) : raw;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "上下文: {Context}")]
        public static partial void LogInformation1(ILogger logger, string context);

    }
}