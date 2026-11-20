using FreeSql;

using Microsoft.Extensions.Logging;

using Quartz;

using RuoYi.Infrastructure.Scheduling;

namespace RuoYi.Modules.Demo.Jobs;

/// <summary>
/// 正常任务-类继承示例（对应源端 TestClassJobExecutor，继承 AbstractJobExecutor）。
/// 源端未显式标注 @JobExecutor，SnailJob 按类名驼峰注册为 testClassJobExecutor；此处按该名对齐。
/// </summary>
[JobExecutor("testClassJobExecutor", Group = "ruoyi", Description = "正常任务-类继承示例（源 TestClassJobExecutor）")]
public sealed class TestClassJobExecutor(ILogger<TestClassJobExecutor> logger, IJobRetryPolicy retryPolicy, IFreeSql fsql)
    : RuoYiJob(logger, retryPolicy, fsql)
{
    protected override Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        Logger.LogInformation("testClassJobExecutor. jobParams:{JobParams}",
            context.MergedJobDataMap.GetString(JobParamsKey));
        return Task.FromResult(JobExecutionResult.Success("TestJobExecutor测试成功"));
    }
}