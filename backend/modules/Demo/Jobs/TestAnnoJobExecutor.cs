
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// 正常任务-注解任务示例（对应源端 TestAnnoJobExecutor，@JobExecutor(name = "testJobExecutor")）。
/// 仅记录任务参数后返回成功。
/// </summary>
[JobExecutor("testJobExecutor", Group = SchedulingConstants.DemoGroup, Description = "正常任务-注解任务示例（源 TestAnnoJobExecutor）")]
public sealed partial class TestAnnoJobExecutor(ILogger<TestAnnoJobExecutor> logger, IJobRetryPolicy retryPolicy, IJobLogWriter jobLogWriter)
    : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var jobParams = context.MergedJobDataMap.GetString(JobParamsKey);
        var wfContext = context.MergedJobDataMap.GetString(WfContextKey);
        Log.LogInformation1(Logger, jobParams, wfContext);
        return Task.FromResult(JobExecutionResult.Success("测试成功"));
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "testJobExecutor. jobParams:{JobParams} wfContext:{WfContext}")]
        public static partial void LogInformation1(ILogger logger, string? jobParams, string? wfContext);

    }
}