using Microsoft.Extensions.Logging;

using Quartz;

using Mediator;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Application.Ports;

namespace MudAdmin.Modules.OrgSync.Jobs;

/// <summary>
/// 组织同步定时任务：遍历所有启用源各跑一轮（trigger_type=scheduled）。
/// 单源失败不阻断其余源；全部成功才算成功，存在失败源时汇总报错（运行明细仍以 org_sync_run 为准）。
/// </summary>
[JobExecutor("orgSync", Group = "orgsync", Description = "第三方组织与用户同步")]
[DisallowConcurrentExecution]
public sealed partial class OrgSyncJob(
    ILogger<OrgSyncJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMediator mediator,
    IOrgSyncSourceRepository sourceRepository) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        var sources = await sourceRepository.ListAsync(true, ct);
        if (sources.Count == 0)
        {
            return JobExecutionResult.Skipped("无启用的同步源");
        }

        var okCount = 0;
        var failures = new List<string>();
        foreach (var source in sources)
        {
            try
            {
                await mediator.Send(new TriggerOrgSyncRunCommand(source.Id, OrgSyncExecutor.TriggerScheduled), ct);
                okCount++;
            }
            catch (Exception ex)
            {
                // 单源失败已在 Executor 内落 org_sync_run 失败记录，这里仅汇总，不吞异常语义
                Log.SourceFailed(logger, source.Source, source.DisplayName, ex.Message);
                failures.Add($"{source.DisplayName}：{ex.Message}");
            }
        }

        if (failures.Count > 0)
        {
            return JobExecutionResult.Failure($"成功 {okCount}/{sources.Count} 个源；失败：{string.Join("；", failures)}");
        }
        return JobExecutionResult.Success($"完成 {okCount} 个同步源");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "组织同步源执行失败：source={Source}，名称={DisplayName}，原因={Reason}")]
        public static partial void SourceFailed(ILogger logger, string source, string displayName, string reason);
    }
}
