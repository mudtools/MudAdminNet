using System.Text.Json;


using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// DAG 工作流任务-模拟微信账单（对应源端 WechatBillTask，@JobExecutor(name = "wechatBillTask")）：
/// 读取 wfContext.settlementDate，生成微信账单写入上下文 wechat 键，并持久化回 JobDataMap。
/// </summary>
[JobExecutor("wechatBillTask", Group = SchedulingConstants.DemoGroup, Description = "DAG工作流任务-模拟微信账单")]
public sealed partial class WechatBillTask(ILogger<WechatBillTask> logger, IJobRetryPolicy retryPolicy, IJobLogWriter jobLogWriter)
    : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var wfContext = ParseWfContext(context);
        var raw = wfContext.GetValueOrDefault("settlementDate");
        var settlementDate = string.IsNullOrEmpty(raw) || raw == "sysdate"
            ? DateUtils.Format(DateTime.UtcNow)
            : raw;
        var bill = new BillDto(123456789L, "wechat", settlementDate, 1234.56m);
        wfContext["wechat"] = JsonSerializer.Serialize(bill, JsonOptions);

        await UpdatePersistedWfContextAsync(context, wfContext, ct);
        if (Logger.IsEnabled(LogLevel.Information))
        {
            var contextText = SerializeWfContext(wfContext);
            Log.LogInformation1(Logger, contextText);
        }
        return JobExecutionResult.Success($"微信账单生成：{JsonSerializer.Serialize(bill, JsonOptions)}");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "上下文: {Context}")]
        public static partial void LogInformation1(ILogger logger, string context);

    }
}