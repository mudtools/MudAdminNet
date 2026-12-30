using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 自动回归登记服务：<see cref="AiEvalAutoRegressionOptions.Enabled"/> 开启后，对 <c>Source=automation</c>
/// 且成功/停止收口的运行，以既有 trace 装配入口在请求内自动生成用例并并入该智能体发布版本的默认回归集。
/// 不新增 Quartz 切片任务；关闭时只保留手工一键生成。
/// </summary>
public sealed class AiEvalAutoRegressionService(
    IAiEvalSetStore sets,
    IAiEvalCaseStore cases,
    IExecutionEventStore events,
    IAiWorkflowCheckpointStore checkpoints,
    IOptions<AiEvalAutoRegressionOptions> options,
    TimeProvider clock,
    ILogger<AiEvalAutoRegressionService> logger)
{
    /// <summary>默认回归集名称（按智能体发布版本唯一）。</summary>
    public const string DefaultSetName = "默认回归集";

    private readonly AiEvalAutoRegressionOptions _options = options?.Value
        ?? throw new ArgumentNullException(nameof(options));

    /// <summary>
    /// 登记一条生产运行为默认回归用例：总闸关闭、非自动运行或未成功/停止收口时直接忽略；
    /// 同一来源运行重复登记幂等跳过，失败只告警不影响生产运行收口。
    /// </summary>
    public async Task RegisterDefaultAsync(SysAiWorkflowRun run, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (!_options.Enabled || run.Source != SysAiWorkflowRun.SourceAutomation)
        {
            return;
        }

        if (run.Status != AiWorkflowRunStatuses.Succeeded && run.Status != AiWorkflowRunStatuses.Cancelled)
        {
            return;
        }

        var timeline = await events.ListByRunAsync(run.Id, ct).ConfigureAwait(false);
        if (timeline.Count == 0)
        {
            return;
        }

        var checkpointList = await checkpoints.ListByRunAsync(run.Id, ct).ConfigureAwait(false);
        var canvas = checkpointList.Count == 0 ? null : AiEvalTraceSupport.TryRestore(checkpointList[0].StateJson);
        var source = new AiEvalTraceSource(run.Id, canvas?.Query ?? string.Empty,
            AiEvalTraceSupport.ToVariables(canvas));

        var target = await FindOrCreateDefaultSetAsync(run, ct).ConfigureAwait(false);
        var existingCases = await cases.ListBySetAsync(target.Id, ct).ConfigureAwait(false);
        if (existingCases.Any(item => item.SourceRunId == run.Id))
        {
            return;
        }

        var evalCase = AiEvalTraceSupport.BuildCase(source, timeline);
        evalCase.SetId = target.Id;
        await cases.CreateAsync(evalCase, ct).ConfigureAwait(false);
        await sets.SetCasesCountAsync(target.Id, existingCases.Count + 1, clock.GetUtcNow().UtcDateTime, ct)
            .ConfigureAwait(false);
    }

    /// <summary>按智能体发布版本定位默认回归集，缺失时创建系统归属集（仅超管可见）。</summary>
    private async Task<SysAiEvalSet> FindOrCreateDefaultSetAsync(SysAiWorkflowRun run, CancellationToken ct)
    {
        var rows = await sets.ListByOwnerAsync(null, 1000, ct).ConfigureAwait(false);
        var existing = rows.FirstOrDefault(item =>
            item.Name == DefaultSetName && item.AgentId == run.AgentId
            && item.AgentVersionId == run.AgentVersionId);
        if (existing is not null)
        {
            return existing;
        }

        var created = await sets.CreateAsync(new SysAiEvalSet
        {
            Name = DefaultSetName,
            Description = "自动回归生成的系统默认评测集",
            OwnerUserId = null,
            AgentId = run.AgentId,
            AgentVersionId = run.AgentVersionId,
        }, ct).ConfigureAwait(false);
        AiEvalRegressionLog.LogAutoRegressionSetCreated(logger, created.Id, run.AgentVersionId);
        return created;
    }
}
