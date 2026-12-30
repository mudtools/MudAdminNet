using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;

using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 回归评测服务：由生产轨迹转换评测集，多策略批量执行并用 LLM-as-judge 打分汇总为回归报告。
/// <para>
/// 批跑受 <see cref="AiReplayOptions"/> 总闸与并发上限约束；执行统一经 <see cref="IAiEvalExecutionPort"/>
/// （AI 层按发布快照编译并以策略模型键执行），模块不解析快照、不直接接触适配器。
/// 单条用例执行/评判失败按 0 分收敛并记录理由，不使整批失败（执行事实仍完整留痕）。
/// </para>
/// <para>
/// 本类保持既有构造签名与公开 API 不变，内部拆分为建集（<see cref="AiEvalSetBuilder"/>）、
/// 批跑（<see cref="AiEvalBatchRunner"/>）、评判（<see cref="AiEvalJudge"/>）、
/// 报告（<see cref="AiEvalReportComposer"/>）与编解码（<see cref="AiEvalJsonCodec"/>）协作者。
/// </para>
/// </summary>
public sealed class AiEvalService
{
    private readonly IAiEvalRunStore _runs;
    private readonly AiEvalSetBuilder _setBuilder;
    private readonly AiEvalBatchRunner _batchRunner;

    public AiEvalService(
        IAiEvalSetStore sets,
        IAiEvalCaseStore cases,
        IAiEvalRunStore runs,
        IExecutionEventStore events,
        IAiWorkflowCheckpointStore checkpoints,
        IAiEvalExecutionPort executor,
        IAiNodeModelInvoker judgeModel,
        IOptions<AiReplayOptions> replayOptions,
        IOptions<AiEvalAutoRegressionOptions> autoRegression,
        TimeProvider clock,
        ILogger<AiEvalService> logger)
    {
        _runs = runs ?? throw new ArgumentNullException(nameof(runs));
        _ = sets ?? throw new ArgumentNullException(nameof(sets));
        _ = cases ?? throw new ArgumentNullException(nameof(cases));
        _ = events ?? throw new ArgumentNullException(nameof(events));
        _ = checkpoints ?? throw new ArgumentNullException(nameof(checkpoints));
        _ = executor ?? throw new ArgumentNullException(nameof(executor));
        _ = judgeModel ?? throw new ArgumentNullException(nameof(judgeModel));
        var options = replayOptions?.Value ?? throw new ArgumentNullException(nameof(replayOptions));
        _ = clock ?? throw new ArgumentNullException(nameof(clock));
        _ = logger ?? throw new ArgumentNullException(nameof(logger));

        _setBuilder = new AiEvalSetBuilder(sets, cases, events, checkpoints, clock);
        _batchRunner = new AiEvalBatchRunner(sets, cases, runs, executor, options, autoRegression, clock, logger,
            new AiEvalJudge(judgeModel));
    }

    /// <summary>
    /// 由生产轨迹创建评测集：逐条读取事件时间线与最早检查点，提取 query + 初始变量为输入、终端节点输出为期望。
    /// </summary>
    public Task<SysAiEvalSet> CreateSetFromRunAsync(AiEvalSetDraft draft, CancellationToken ct = default)
        => _setBuilder.CreateSetFromRunAsync(draft, ct);

    /// <summary>
    /// 按多个策略批量执行评测集并输出回归报告：全部「用例 × 策略」组合并发受限地执行，
    /// 逐条 LLM-as-judge 打分后按策略聚合，终态写回 <c>sys_ai_eval_run</c>。
    /// </summary>
    public Task<SysAiEvalRun> BatchRunAsync(long evalSetId, IReadOnlyList<AiEvalStrategy> strategies,
        CancellationToken ct = default)
        => _batchRunner.BatchRunAsync(evalSetId, strategies, ct);

    /// <summary>
    /// 图谱收益评测：同一评测集在基线（无图谱）与图谱策略下各跑一遍，量化多跳问题占比、
    /// 答案质量增益与图谱侧引用准确率；三项同时达阈值才允许默认推荐开启图谱抽取。
    /// 结论写入本次运行的 <c>report_json</c>（GraphBenefit 段），作为留档。
    /// </summary>
    public Task<AiEvalGraphBenefitSummary> RunGraphBenefitAsync(long evalSetId,
        AiEvalStrategy baseline, AiEvalStrategy graph, IReadOnlyList<long> multiHopCaseIds,
        CancellationToken ct = default)
        => _batchRunner.RunGraphBenefitAsync(evalSetId, baseline, graph, multiHopCaseIds, ct);

    /// <summary>按运行 ID 读取评测运行（含报告 JSON）。</summary>
    public Task<SysAiEvalRun?> GetRunAsync(long runId, CancellationToken ct = default)
        => _runs.GetAsync(runId, ct);
}
