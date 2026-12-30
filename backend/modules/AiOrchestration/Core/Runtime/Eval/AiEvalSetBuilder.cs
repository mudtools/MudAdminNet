using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 评测集构建器：由生产轨迹（事件时间线 + 最早检查点）转换出评测用例，
/// 提取 query + 初始变量为输入、终端节点输出为期望。
/// </summary>
internal sealed class AiEvalSetBuilder(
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
    /// 由生产轨迹创建评测集：逐条读取事件时间线与最早检查点，提取 query + 初始变量为输入、终端节点输出为期望。
    /// </summary>
    public async Task<SysAiEvalSet> CreateSetFromRunAsync(AiEvalSetDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (string.IsNullOrWhiteSpace(draft.Name))
        {
            throw new ArgumentException("评测集名称不能为空", nameof(draft));
        }

        if (draft.SourceRunIds.Count == 0)
        {
            throw new ArgumentException("至少需要一条来源轨迹", nameof(draft));
        }

        if (double.IsNaN(draft.Threshold) || draft.Threshold is < 0 or > 1)
        {
            throw new ArgumentException("达标阈值必须在 0~1 之间", nameof(draft));
        }

        var set = await _sets.CreateAsync(new SysAiEvalSet
        {
            Name = draft.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim(),
            OwnerUserId = draft.OwnerUserId,
            AgentId = draft.AgentId,
            AgentVersionId = draft.AgentVersionId,
        }, ct).ConfigureAwait(false);

        foreach (var runId in draft.SourceRunIds)
        {
            var evalCase = await BuildCaseFromRunAsync(set.Id, runId, draft.Threshold, ct).ConfigureAwait(false);
            await _cases.CreateAsync(evalCase, ct).ConfigureAwait(false);
            set.CasesCount++;
        }

        await _sets.SetCasesCountAsync(set.Id, set.CasesCount, clock.GetUtcNow().UtcDateTime, ct)
            .ConfigureAwait(false);
        return set;
    }

    /// <summary>单条轨迹转用例：终态输出优先、其次最后完成节点输出；无检查点时仅保留 query 空壳。</summary>
    public async Task<SysAiEvalCase> BuildCaseFromRunAsync(long setId, long runId, double threshold,
        CancellationToken ct)
    {
        var timeline = await _events.ListByRunAsync(runId, ct).ConfigureAwait(false);
        var checkpointList = await _checkpoints.ListByRunAsync(runId, ct).ConfigureAwait(false);
        var canvas = checkpointList.Count == 0 ? null : AiEvalTraceSupport.TryRestore(checkpointList[0].StateJson);

        var source = new AiEvalTraceSource(runId, canvas?.Query ?? string.Empty,
            AiEvalTraceSupport.ToVariables(canvas));
        var evalCase = AiEvalTraceSupport.BuildCase(source, timeline);
        evalCase.SetId = setId;
        evalCase.Threshold = threshold;
        return evalCase;
    }

    /// <summary>
    /// trace 装配器纯函数入口（不注入外部端口、可单测）：依据事件类型重建用例输入与期望，
    /// 复用 <see cref="AiEvalJsonCodec"/> 的存储口径；期望缺省以该 run 实际终答为基线。
    /// </summary>
    public static SysAiEvalCase BuildCasesFromEvents(AiEvalTraceSource run,
        IReadOnlyList<AiExecutionEventRow> events, string? expectation = null)
        => AiEvalTraceSupport.BuildCase(run, events, expectation);
}
