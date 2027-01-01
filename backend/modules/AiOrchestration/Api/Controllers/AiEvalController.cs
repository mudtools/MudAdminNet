using System.Text.Json;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dtos;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.Modules.AiOrchestration.Runtime.Replay;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiOrchestration.Controllers;

/// <summary>
/// 回归评测与回放 REST 端点：评测集列表/详情/由轨迹创建、按策略批跑、运行报告，
/// 以及生产运行的事件时间线与两次运行 diff。<para>
/// 权限只新增 <c>ai:eval:list</c> / <c>ai:eval:manage</c>：评测集与回放涉及生产轨迹，
/// 需独立权限；读动作一律 <c>ai:eval:list</c>，写动作（建集/批跑）<c>ai:eval:manage</c>。
/// </para><para>
/// 数据可见性：评测集仅归属人与超管可见；回放时间线/diff 为只读事件查询，不触发任何执行副作用。
/// </para>
/// </summary>
[ApiController]
[Route("ai/orchestration/eval")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class AiEvalController(
    IAiEvalSetStore sets,
    IAiEvalCaseStore cases,
    IAiEvalRunStore runs,
    IAiEvalRunOpsQueries evalOps,
    AiEvalService evalService,
    AiReplayService replay,
    IExecutionEventStore events,
    IAiWorkflowRunStore workflowRuns,
    AiEvalFromRunService fromRun,
    ICurrentUser currentUser,
    AiCheckpointForkService forkService,
    IServiceScopeFactory scopeFactory) : ControllerBase
{
    /// <summary>列表默认与最大条数。</summary>
    private const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    /// <summary>可作评测数据源的运行终态：Succeeded（completed）/ Cancelled（stopped）。</summary>
    private static readonly HashSet<string> EvalDataSources = new(StringComparer.Ordinal)
    {
        AiWorkflowRunStatuses.Succeeded,
        AiWorkflowRunStatuses.Cancelled,
    };

    /// <summary>评测集列表：仅本人（超管全部），按创建时间倒序。</summary>
    [HttpGet("sets")]
    [RequirePermission("ai:eval:list")]
    [OperLog("查询评测集列表", BusinessType.Query, Action = "查询", Target = "回归评测")]
    public async Task<R<IReadOnlyList<AiEvalSetView>>> Sets([FromQuery] int? limit, CancellationToken ct)
    {
        var effectiveLimit = ResolveLimit(limit);
        var owner = currentUser.IsAdmin ? null : currentUser.UserId;
        var rows = await sets.ListByOwnerAsync(owner, effectiveLimit, ct).ConfigureAwait(false);
        return R.Ok<IReadOnlyList<AiEvalSetView>>(rows.Select(ToSetView).ToList());
    }

    /// <summary>评测集详情（含用例明细）：非归属人且非超管不可见。</summary>
    [HttpGet("sets/{setId:long}")]
    [RequirePermission("ai:eval:list")]
    [OperLog("查询评测集详情", BusinessType.Query, Action = "查询", Target = "回归评测")]
    public async Task<R<AiEvalSetDetail>> SetDetail(long setId, CancellationToken ct)
    {
        var set = await sets.GetAsync(setId, ct).ConfigureAwait(false);
        if (set is null)
        {
            return R.Fail<AiEvalSetDetail>($"评测集 {setId} 不存在");
        }

        if (!CanAccess(set))
        {
            return R.Fail<AiEvalSetDetail>("无权查看该评测集");
        }

        var caseRows = await cases.ListBySetAsync(setId, ct).ConfigureAwait(false);
        return R.Ok(new AiEvalSetDetail(ToSetView(set),
            caseRows.Select(static row => new AiEvalCaseView(row.Id, row.Title, row.InputJson,
                row.ExpectationJson, row.SourceRunId, row.Threshold)).ToList()));
    }

    /// <summary>
    /// 由生产轨迹创建评测集：逐条轨迹提取 query + 初始变量与终端输出作为期望。
    /// 归属人恒取当前登录用户，入参中的归属人不生效。
    /// </summary>
    [HttpPost("sets/from-runs")]
    [RequirePermission("ai:eval:manage")]
    [OperLog("创建评测集", BusinessType.Insert, Action = "创建", Target = "回归评测")]
    public async Task<R<AiEvalSetDetail>> CreateFromRuns(
        [FromBody] AiEvalSetCreateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var draft = new AiEvalSetDraft(request.Name, request.Description, request.AgentId,
            request.AgentVersionId, currentUser.UserId, request.SourceRunIds, request.Threshold);
        var set = await evalService.CreateSetFromRunAsync(draft, ct).ConfigureAwait(false);
        var caseRows = await cases.ListBySetAsync(set.Id, ct).ConfigureAwait(false);
        return R.Ok(new AiEvalSetDetail(ToSetView(set),
            caseRows.Select(static row => new AiEvalCaseView(row.Id, row.Title, row.InputJson,
                row.ExpectationJson, row.SourceRunId, row.Threshold)).ToList()));
    }

    /// <summary>
    /// 由单条生产轨迹创建评测集：仅成功（completed）/停止（stopped）终态可作数据源，缺事件拒绝；
    /// 期望缺省以该 run 实际输出为基线，同来源运行重复提交幂等返回既有评测集。
    /// </summary>
    [HttpPost("sets/from-run")]
    [RequirePermission("ai:eval:manage")]
    [OperLog("由单条轨迹创建评测集", BusinessType.Insert, Action = "创建", Target = "回归评测")]
    public async Task<R<AiEvalSetDetail>> CreateFromRun([FromBody] AiEvalFromRunRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await workflowRuns.GetAsync(request.RunId, ct).ConfigureAwait(false);
        if (run is null)
        {
            return FailWithCode<AiEvalSetDetail>("EVAL_RUN_NOT_FOUND", $"生产运行 {request.RunId} 不存在");
        }

        if (!EvalDataSources.Contains(run.Status))
        {
            return FailWithCode<AiEvalSetDetail>("EVAL_RUN_NOT_COMPLETED",
                $"生产运行 {request.RunId} 状态 {run.Status} 不是成功/停止终态，不能作为评测数据源");
        }

        var timeline = await events.ListByRunAsync(request.RunId, ct).ConfigureAwait(false);
        if (timeline.Count == 0)
        {
            return FailWithCode<AiEvalSetDetail>("EVAL_EVENTS_MISSING",
                $"生产运行 {request.RunId} 没有事件时间线，无法生成用例");
        }

        try
        {
            var set = await fromRun.CreateFromRunAsync(run, request.Label, request.Expectation,
                currentUser.UserId ?? 0, ct).ConfigureAwait(false);
            var caseRows = await cases.ListBySetAsync(set.Id, ct).ConfigureAwait(false);
            return R.Ok(new AiEvalSetDetail(ToSetView(set),
                caseRows.Select(static row => new AiEvalCaseView(row.Id, row.Title, row.InputJson,
                    row.ExpectationJson, row.SourceRunId, row.Threshold)).ToList()));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return R.Fail<AiEvalSetDetail>(ex.Message);
        }
    }

    /// <summary>
    /// 按多个策略批量执行评测集并返回回归报告。请求内同步执行，
    /// 并发与总闸受 <c>Ai:Replay</c> 配置约束；单条失败按 0 分收敛，不使整批失败。
    /// </summary>
    [HttpPost("sets/{setId:long}/runs")]
    [RequirePermission("ai:eval:manage")]
    [OperLog("发起评测批跑", BusinessType.Insert, Action = "批跑", Target = "回归评测")]
    public async Task<R<AiEvalRunView>> BatchRun(long setId,
        [FromBody] AiEvalBatchRunRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var set = await sets.GetAsync(setId, ct).ConfigureAwait(false);
        if (set is null)
        {
            return R.Fail<AiEvalRunView>($"评测集 {setId} 不存在");
        }

        if (!CanAccess(set))
        {
            return R.Fail<AiEvalRunView>("无权操作该评测集");
        }

        var invalid = request.Strategies.FirstOrDefault(
            static strategy => !AiEvalReplayModes.IsValid(strategy.ReplayMode));
        if (invalid is not null)
        {
            return FailWithCode<AiEvalRunView>("INVALID_REPLAY_MODE",
                $"评测策略 ReplayMode 非法（{invalid.ReplayMode ?? "null"}），仅支持 live / recorded");
        }

        var strategies = request.Strategies
            .Select(static strategy => new AiEvalStrategy(strategy.Label, strategy.ModelKey,
                strategy.ReplayMode, strategy.CitationFocused))
            .ToList();
        try
        {
            var run = await evalService.BatchRunAsync(setId, strategies, ct).ConfigureAwait(false);
            return R.Ok(ToRunView(run));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return R.Fail<AiEvalRunView>(ex.Message);
        }
    }

    /// <summary>
    /// 图谱收益评测：同一评测集在基线（无图谱）与图谱策略下各跑一遍，量化多跳问题占比、
    /// 答案质量增益与图谱侧引用准确率；结论回写运行报告留档，仅三项同时达阈值才推荐默认开启图谱。
    /// 总闸关闭或评测集不可用时按失败文案返回，不抛 500。
    /// </summary>
    [HttpPost("sets/{setId:long}/graph-benefit")]
    [RequirePermission("ai:eval:manage")]
    [OperLog("发起图谱收益评测", BusinessType.Insert, Action = "评测", Target = "回归评测")]
    public async Task<R<AiEvalGraphBenefitSummary>> GraphBenefit(long setId,
        [FromBody] AiEvalGraphBenefitRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var set = await sets.GetAsync(setId, ct).ConfigureAwait(false);
        if (set is null)
        {
            return R.Fail<AiEvalGraphBenefitSummary>($"评测集 {setId} 不存在");
        }

        if (!CanAccess(set))
        {
            return R.Fail<AiEvalGraphBenefitSummary>("无权操作该评测集");
        }

        try
        {
            var baseline = new AiEvalStrategy(request.Baseline.Label, request.Baseline.ModelKey,
                request.Baseline.ReplayMode, request.Baseline.CitationFocused);
            var graph = new AiEvalStrategy(request.Graph.Label, request.Graph.ModelKey,
                request.Graph.ReplayMode, request.Graph.CitationFocused);
            var summary = await evalService.RunGraphBenefitAsync(setId, baseline, graph,
                request.MultiHopCaseIds, ct).ConfigureAwait(false);
            return R.Ok(summary);
        }
        catch (ArgumentException ex)
        {
            return R.Fail<AiEvalGraphBenefitSummary>(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return R.Fail<AiEvalGraphBenefitSummary>(ex.Message);
        }
    }

    /// <summary>
    /// 评测集的运行记录：归属校验后按创建时间倒序列出，供「运行报告」入口回看历史批跑。
    /// </summary>
    [HttpGet("sets/{setId:long}/runs")]
    [RequirePermission("ai:eval:list")]
    [OperLog("查询评测运行记录", BusinessType.Query, Action = "查询", Target = "回归评测")]
    public async Task<R<IReadOnlyList<AiEvalRunView>>> SetRuns(long setId,
        [FromQuery] int? limit, CancellationToken ct)
    {
        var set = await sets.GetAsync(setId, ct).ConfigureAwait(false);
        if (set is null)
        {
            return R.Fail<IReadOnlyList<AiEvalRunView>>($"评测集 {setId} 不存在");
        }

        if (!CanAccess(set))
        {
            return R.Fail<IReadOnlyList<AiEvalRunView>>("无权查看该评测集的运行记录");
        }

        var rows = await runs.ListBySetAsync(setId, ResolveLimit(limit), ct).ConfigureAwait(false);
        return R.Ok<IReadOnlyList<AiEvalRunView>>(rows.Select(ToRunView).ToList());
    }

    /// <summary>评测运行详情与回归报告：经评测集归属校验后可见。</summary>
    [HttpGet("runs/{runId:long}")]
    [RequirePermission("ai:eval:list")]
    [OperLog("查询评测运行报告", BusinessType.Query, Action = "查询", Target = "回归评测")]
    public async Task<R<AiEvalRunView>> RunDetail(long runId, CancellationToken ct)
    {
        var run = await evalService.GetRunAsync(runId, ct).ConfigureAwait(false);
        if (run is null)
        {
            return R.Fail<AiEvalRunView>($"评测运行 {runId} 不存在");
        }

        var set = await sets.GetAsync(run.EvalSetId, ct).ConfigureAwait(false);
        if (set is null || !CanAccess(set))
        {
            // 评测集缺失（悬垂运行）时同样拒绝：不得因短路跳过归属校验而泄露报告
            return R.Fail<AiEvalRunView>("无权查看该评测运行");
        }

        return R.Ok(ToRunView(run));
    }

    /// <summary>
    /// 评测运行运维列表（GET /ai/orchestration/eval/runs/ops/page）：
    /// 按状态 / 评测集 / 触发时间筛选、创建时间倒序分页；数据可见性与评测集详情一致（非超管仅本人评测集）。
    /// </summary>
    [HttpGet("runs/ops/page")]
    [RequirePermission("ai:eval:list")]
    [OperLog("AI 运行记录", BusinessType.Query, Action = "查询评测运行记录", Target = "评测运行",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<PageResult<AiEvalRunOpsItem>>> RunOpsPage([FromQuery] AiEvalRunOpsFilter filter,
        CancellationToken ct)
    {
        var ownerUserId = currentUser.IsAdmin ? (long?)null : currentUser.UserId;
        var page = await evalOps.ListAsync(filter, ownerUserId, ct).ConfigureAwait(false);
        if (page.Total == 0)
        {
            return R.Ok(PageResult.Build<AiEvalRunOpsItem>());
        }

        var items = page.Rows.Select(AiRunRecordViews.ToEvalOpsItem).ToArray();
        return R.Ok(PageResult.Build(items, page.Total));
    }

    /// <summary>
    /// 生产运行的事件时间线：默认全量；<paramref name="afterSeq"/> 非空时增量拉取，
    /// 供前端轮询渲染。只读事件表，无副作用。
    /// </summary>
    [HttpGet("replay/timeline")]
    [RequirePermission("ai:eval:list")]
    [OperLog("查询运行事件时间线", BusinessType.Query, Action = "查询", Target = "智能体回放")]
    public async Task<R<IReadOnlyList<AiExecutionEventRow>>> Timeline(
        [FromQuery] long runId, [FromQuery] long? afterSeq, CancellationToken ct)
    {
        var rows = afterSeq is > 0
            ? await events.ListByRunAfterAsync(runId, afterSeq.Value, ct).ConfigureAwait(false)
            : await events.ListByRunAsync(runId, ct).ConfigureAwait(false);
        return R.Ok(rows);
    }

    /// <summary>
    /// 生产运行候选：按智能体倒序返回最近运行，供「由生产轨迹建集」与回放选择运行使用。
    /// 只读运行表，无副作用；评测域权限复用 <c>ai:eval:list</c>。
    /// </summary>
    [HttpGet("source-runs")]
    [RequirePermission("ai:eval:list")]
    [OperLog("查询生产运行候选", BusinessType.Query, Action = "查询", Target = "回归评测")]
    public async Task<R<IReadOnlyList<AiWorkflowRunSummary>>> SourceRuns(
        [FromQuery] long agentId, [FromQuery] int? limit, CancellationToken ct)
    {
        var rows = await workflowRuns.ListByAgentAsync(agentId, ResolveLimit(limit), ct).ConfigureAwait(false);
        return R.Ok<IReadOnlyList<AiWorkflowRunSummary>>(rows.Select(AiWorkflowRunViews.ToSummary).ToList());
    }

    /// <summary>两次运行的节点级 diff：输出正文与命中路由对比，只读。</summary>
    [HttpGet("replay/diff")]
    [RequirePermission("ai:eval:list")]
    [OperLog("对比两次编排运行", BusinessType.Query, Action = "对比", Target = "智能体回放")]
    public async Task<R<AiReplayDiffReport>> Diff(
        [FromQuery] long leftRunId, [FromQuery] long rightRunId, CancellationToken ct)
        => R.Ok(await replay.DiffAsync(leftRunId, rightRunId, ct).ConfigureAwait(false));

    /// <summary>运行检查点摘要列表：不含 StateJson 或画布正文，仅归属人或管理员可见。</summary>
    [HttpGet("replay/checkpoints")]
    [RequirePermission("ai:eval:list")]
    [OperLog("查询运行检查点列表", BusinessType.Query, Action = "查询", Target = "智能体回放")]
    public async Task<R<IReadOnlyList<AiCheckpointSummaryVo>>> Checkpoints(
        [FromQuery] long runId, CancellationToken ct)
    {
        try
        {
            return R.Ok(await forkService.ListCheckpointsAsync(runId, ct).ConfigureAwait(false));
        }
        catch (AiCheckpointForkException ex)
        {
            return FailWithCode<IReadOnlyList<AiCheckpointSummaryVo>>(ex.Code, ex.Message);
        }
    }

    /// <summary>从检查点分叉新运行：同步完成校验与建单，后台独立作用域推进并立即返回新运行句柄。</summary>
    [HttpPost("replay/fork")]
    [RequirePermission("ai:eval:manage")]
    [OperLog("分叉编排运行", BusinessType.Insert, Action = "分叉", Target = "智能体回放")]
    public async Task<R<AiReplayForkResult>> Fork(
        [FromBody] AiReplayForkRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        AiForkPreparation preparation;
        try
        {
            preparation = await forkService.PrepareForkAsync(request, ct).ConfigureAwait(false);
        }
        catch (AiCheckpointForkException ex)
        {
            return FailWithCode<AiReplayForkResult>(ex.Code, ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return R.Fail<AiReplayForkResult>(ex.Message);
        }

        _ = Task.Run(async () =>
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var backgroundFork = scope.ServiceProvider.GetRequiredService<AiCheckpointForkService>();
            await backgroundFork.RunPreparedForkAsync(preparation, CancellationToken.None).ConfigureAwait(false);
        }, CancellationToken.None);
        return R.Ok(preparation.Result);
    }

    /// <summary>归属校验：超管忽略，其余仅归属人本人可见。</summary>
    private bool CanAccess(SysAiEvalSet set)
        => currentUser.IsAdmin || set.OwnerUserId == currentUser.UserId;

    private static R<T> FailWithCode<T>(string code, string message)
    {
        var result = R.Fail<T>(message);
        result.ErrorCode = code;
        return result;
    }

    private static int ResolveLimit(int? limit)
        => limit is > 0 ? Math.Clamp(limit.Value, 1, MaxLimit) : DefaultLimit;

    private static AiEvalSetView ToSetView(SysAiEvalSet set) => new(
        set.Id,
        set.Name,
        set.Description,
        set.OwnerUserId,
        set.AgentId,
        set.AgentVersionId,
        set.CasesCount,
        set.CreateTime);

    private static AiEvalRunView ToRunView(SysAiEvalRun run)
    {
        // 报告解析失败（历史脏数据）不阻塞详情读取，仅 Report 置空
        return new AiEvalRunView(
            run.Id,
            run.EvalSetId,
            run.StrategyLabel,
            run.Status,
            run.TotalCases,
            run.PassedCases,
            run.AvgScore,
            run.ErrorCode,
            run.ErrorMessage,
            run.StartedAt,
            run.FinishedAt,
            ParseReport(run.ReportJson));
    }

    private static AiEvalReport? ParseReport(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AiEvalReport>(json, JsonDefaults.Storage);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
