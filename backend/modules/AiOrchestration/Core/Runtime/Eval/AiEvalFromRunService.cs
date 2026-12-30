using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 由单条生产轨迹创建评测集的服务：校验运行终态与事件存在后，经 trace 装配器生成用例，
/// 归属人取当前操作用户；同一来源运行重复提交幂等返回既有评测集，不重复建集。
/// </summary>
public sealed class AiEvalFromRunService(
    IAiEvalSetStore sets,
    IAiEvalCaseStore cases,
    IExecutionEventStore events,
    IAiWorkflowCheckpointStore checkpoints,
    TimeProvider clock)
{
    private readonly IAiEvalSetStore _sets = sets ?? throw new ArgumentNullException(nameof(sets));
    private readonly IAiEvalCaseStore _cases = cases ?? throw new ArgumentNullException(nameof(cases));
    private readonly IExecutionEventStore _events = events ?? throw new ArgumentNullException(nameof(events));
    private readonly IAiWorkflowCheckpointStore _checkpoints = checkpoints
        ?? throw new ArgumentNullException(nameof(checkpoints));

    /// <summary>
    /// 创建评测集：仅 <c>Succeeded</c>（completed）/ <c>Cancelled</c>（stopped）终态可作数据源，
    /// 事件为空拒绝；<paramref name="expectation"/> 覆盖默认终答期望。
    /// </summary>
    public async Task<SysAiEvalSet> CreateFromRunAsync(SysAiWorkflowRun run, string name, string? expectation,
        long ownerUserId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("评测集名称不能为空", nameof(name));
        }

        if (run.Status != AiWorkflowRunStatuses.Succeeded && run.Status != AiWorkflowRunStatuses.Cancelled)
        {
            throw new ArgumentException($"仅成功/停止终态的运行可作为评测数据源：{run.Id} 状态 {run.Status}",
                nameof(run));
        }

        var timeline = await _events.ListByRunAsync(run.Id, ct).ConfigureAwait(false);
        if (timeline.Count == 0)
        {
            throw new ArgumentException($"生产运行没有事件时间线：{run.Id}", nameof(run));
        }

        var existing = await FindExistingSetAsync(run, ownerUserId, ct).ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        var checkpointList = await _checkpoints.ListByRunAsync(run.Id, ct).ConfigureAwait(false);
        var canvas = checkpointList.Count == 0 ? null : AiEvalTraceSupport.TryRestore(checkpointList[0].StateJson);
        var source = new AiEvalTraceSource(run.Id, canvas?.Query ?? string.Empty,
            AiEvalTraceSupport.ToVariables(canvas));
        var evalCase = AiEvalSetBuilder.BuildCasesFromEvents(source, timeline, expectation);

        var set = await _sets.CreateAsync(new SysAiEvalSet
        {
            Name = name.Trim(),
            Description = $"由生产运行 {run.Id} 自动生成",
            OwnerUserId = ownerUserId,
            AgentId = run.AgentId,
            AgentVersionId = run.AgentVersionId,
        }, ct).ConfigureAwait(false);
        evalCase.SetId = set.Id;
        await _cases.CreateAsync(evalCase, ct).ConfigureAwait(false);
        await _sets.SetCasesCountAsync(set.Id, 1, clock.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
        return set;
    }

    /// <summary>幂等定位：同归属人 + 智能体发布版本下已包含该来源运行的评测集。</summary>
    private async Task<SysAiEvalSet?> FindExistingSetAsync(SysAiWorkflowRun run, long ownerUserId,
        CancellationToken ct)
    {
        var rows = await _sets.ListByOwnerAsync(ownerUserId, 1000, ct).ConfigureAwait(false);
        foreach (var set in rows.Where(item => item.AgentId == run.AgentId
                     && item.AgentVersionId == run.AgentVersionId))
        {
            var caseRows = await _cases.ListBySetAsync(set.Id, ct).ConfigureAwait(false);
            if (caseRows.Any(item => item.SourceRunId == run.Id))
            {
                return set;
            }
        }

        return null;
    }
}
