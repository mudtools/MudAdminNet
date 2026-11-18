using RuoYi.Api.Contracts.Scheduling;
using Microsoft.Extensions.Logging;
using Quartz;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// 正常任务-注解任务示例（对应源端 TestAnnoJobExecutor，@JobExecutor(name = "testJobExecutor")）。
/// 仅记录任务参数后返回成功。
/// </summary>
[JobExecutor("testJobExecutor", Group = "ruoyi", Description = "正常任务-注解任务示例（源 TestAnnoJobExecutor）")]
public sealed class TestAnnoJobExecutor(ILogger<TestAnnoJobExecutor> logger, IJobRetryPolicy retryPolicy)
    : RuoYiJob(logger, retryPolicy)
{
    protected override Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        var jobParams = context.MergedJobDataMap.GetString(JobParamsKey);
        var wfContext = context.MergedJobDataMap.GetString(WfContextKey);
        Logger.LogInformation("testJobExecutor. jobParams:{JobParams} wfContext:{WfContext}", jobParams, wfContext);
        return Task.FromResult(JobExecutionResult.Success("测试成功"));
    }
}