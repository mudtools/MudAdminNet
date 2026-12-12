
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;

namespace MudAdmin.Modules.Demo.Jobs;

/// <summary>
/// 正常任务-类继承示例（对应源端 TestClassJobExecutor，继承 AbstractJobExecutor）。
/// 源端未显式标注 @JobExecutor，SnailJob 按类名驼峰注册为 testClassJobExecutor；此处按该名对齐。
/// </summary>
[JobExecutor("testClassJobExecutor", Group = SchedulingConstants.DemoGroup, Description = "正常任务-类继承示例（源 TestClassJobExecutor）")]
public sealed partial class TestClassJobExecutor(ILogger<TestClassJobExecutor> logger, IJobRetryPolicy retryPolicy, IJobLogWriter jobLogWriter)
    : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
    {
        if (Logger.IsEnabled(LogLevel.Information))
        {
            var jobParams = context.MergedJobDataMap.GetString(JobParamsKey);
            Log.LogInformation1(Logger, jobParams);
        }
        return Task.FromResult(JobExecutionResult.Success("TestJobExecutor测试成功"));
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "testClassJobExecutor. jobParams:{JobParams}")]
        public static partial void LogInformation1(ILogger logger, string? jobParams);

    }
}