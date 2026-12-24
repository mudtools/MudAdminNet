using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 回归评测服务（FR-F.4）：由生产轨迹转换评测集，多策略批量执行并用 LLM-as-judge 打分汇总为回归报告。
/// <para>
/// 批跑受 <see cref="AiReplayOptions"/> 总闸与并发上限约束；执行统一经 <see cref="IAiEvalExecutionPort"/>
/// （AI 层按发布快照编译并以策略模型键执行），模块不解析快照、不直接接触适配器。
/// 单条用例执行/评判失败按 0 分收敛并记录理由，不使整批失败（执行事实仍完整留痕）。
/// </para>
/// </summary>
public sealed partial class AiEvalService(
    IAiEvalSetStore sets,
    IAiEvalCaseStore cases,
    IAiEvalRunStore runs,
    IExecutionEventStore events,
    IAiWorkflowCheckpointStore checkpoints,
    IAiEvalExecutionPort executor,
    IAiNodeModelInvoker judgeModel,
    IOptions<AiReplayOptions> replayOptions,
    TimeProvider clock,
    ILogger<AiEvalService> logger)
{
    /// <summary>评判系统指令：要求模型只输出 JSON，分数为 0~1 的数值。</summary>
    private const string JudgeSystemInstruction =
        "你是严格的评测裁判。对照期望输出评估实际回答的质量：语义一致、信息正确、满足期望得高分；"
        + "偏离、遗漏关键点或答非所问得低分。只输出 JSON：{\"score\":0.0~1.0,\"reason\":\"简短中文理由\"}。";

    /// <summary>评判请求的最大输出 token。</summary>
    private const int JudgeMaxOutputTokens = 512;

    /// <summary>裁判输出的兜底分数提取（模型常在 JSON 外裹解释性文字）。</summary>
    private static readonly Regex ScorePattern = GetScorePattern();

    private readonly IAiEvalSetStore _sets = sets ?? throw new ArgumentNullException(nameof(sets));
    private readonly IAiEvalCaseStore _cases = cases ?? throw new ArgumentNullException(nameof(cases));
    private readonly IAiEvalRunStore _runs = runs ?? throw new ArgumentNullException(nameof(runs));
    private readonly IExecutionEventStore _events = events ?? throw new ArgumentNullException(nameof(events));
    private readonly IAiWorkflowCheckpointStore _checkpoints = checkpoints
        ?? throw new ArgumentNullException(nameof(checkpoints));
    private readonly IAiEvalExecutionPort _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    private readonly IAiNodeModelInvoker _judgeModel = judgeModel
        ?? throw new ArgumentNullException(nameof(judgeModel));
    private readonly AiReplayOptions _replayOptions = replayOptions?.Value
        ?? throw new ArgumentNullException(nameof(replayOptions));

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

    /// <summary>
    /// 按多个策略批量执行评测集并输出回归报告：全部「用例 × 策略」组合并发受限地执行，
    /// 逐条 LLM-as-judge 打分后按策略聚合，终态写回 <c>sys_ai_eval_run</c>。
    /// </summary>
    public async Task<SysAiEvalRun> BatchRunAsync(long evalSetId, IReadOnlyList<AiEvalStrategy> strategies,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(strategies);
        if (!_replayOptions.Enabled)
        {
            throw new InvalidOperationException($"回放/评测总闸 {AiReplayOptions.SectionName}:Enabled=false，批跑拒绝发起");
        }

        var set = await _sets.GetAsync(evalSetId, ct).ConfigureAwait(false)
            ?? throw new ArgumentException($"评测集不存在：{evalSetId}", nameof(evalSetId));
        var evalCases = await _cases.ListBySetAsync(evalSetId, ct).ConfigureAwait(false);
        if (evalCases.Count == 0)
        {
            throw new ArgumentException($"评测集没有用例：{evalSetId}", nameof(evalSetId));
        }

        if (strategies.Count == 0)
        {
            throw new ArgumentException("至少需要一个评测策略", nameof(strategies));
        }

        var run = await _runs.CreateAsync(new SysAiEvalRun
        {
            EvalSetId = evalSetId,
            StrategyLabel = string.Join(" / ", strategies.Select(static strategy => strategy.Label)),
            StrategyJson = JsonSerializer.Serialize(strategies, JsonDefaults.Storage),
            Status = AiEvalRunStatuses.Pending,
            TotalCases = evalCases.Count * strategies.Count,
        }, ct).ConfigureAwait(false);

        var startedAt = clock.GetUtcNow().UtcDateTime;
        if (!await _runs.TryStartAsync(run.Id, startedAt, ct).ConfigureAwait(false))
        {
            // CAS 未获取执行权：并发重复提交或已被回收，返回当前状态而不抛错
            return await _runs.GetAsync(run.Id, ct).ConfigureAwait(false) ?? run;
        }

        try
        {
            using var gate = new SemaphoreSlim(_replayOptions.MaxEvalParallel, _replayOptions.MaxEvalParallel);
            var tasks = new List<Task<AiEvalCaseScore>>(evalCases.Count * strategies.Count);
            foreach (var evalCase in evalCases)
            {
                foreach (var strategy in strategies)
                {
                    tasks.Add(RunOneAsync(set, evalCase, strategy, gate, ct));
                }
            }

            var scores = await Task.WhenAll(tasks).ConfigureAwait(false);
            var finishedAt = clock.GetUtcNow().UtcDateTime;
            var report = BuildReport(evalSetId, scores, finishedAt);
            var completed = await _runs.CompleteAsync(run.Id, AiEvalRunStatuses.Succeeded,
                report.Cases.Count, report.Strategies.Sum(static item => item.Passed),
                report.Cases.Count == 0 ? 0 : report.Cases.Average(static item => item.Score),
                JsonSerializer.Serialize(report, JsonDefaults.Storage), null, null, finishedAt, ct)
                .ConfigureAwait(false);
            if (!completed)
            {
                Log.LogEvalCompleteConflict(logger, run.Id);
            }

            return await _runs.GetAsync(run.Id, ct).ConfigureAwait(false) ?? run;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 基础设施级失败（存储不可用等）收口为 Failed，保留已执行事实，随后原样上抛
            var finishedAt = clock.GetUtcNow().UtcDateTime;
            await _runs.CompleteAsync(run.Id, AiEvalRunStatuses.Failed, run.TotalCases, 0, 0, null,
                "EVAL_BATCH_FAILED", Truncate(ex.Message, SysAiEvalRun.ErrorMessageMaxLength), finishedAt, ct)
                .ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>按运行 ID 读取评测运行（含报告 JSON）。</summary>
    public Task<SysAiEvalRun?> GetRunAsync(long runId, CancellationToken ct = default)
        => _runs.GetAsync(runId, ct);

    private async Task<AiEvalCaseScore> RunOneAsync(SysAiEvalSet set, SysAiEvalCase evalCase,
        AiEvalStrategy strategy, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var input = ParseInput(evalCase.InputJson);
            AiEvalExecutionResult executed;
            try
            {
                executed = await _executor.ExecuteAsync(set.AgentId, set.AgentVersionId, input, strategy, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new AiEvalCaseScore(evalCase.Id, strategy.Label, strategy.ModelKey, 0, false,
                    $"执行失败：{Truncate(ex.Message, 200)}", "Failed", 0, 0);
            }

            if (string.IsNullOrWhiteSpace(executed.Content))
            {
                var detail = string.IsNullOrEmpty(executed.ErrorCode) ? string.Empty : $"，{executed.ErrorCode}";
                return new AiEvalCaseScore(evalCase.Id, strategy.Label, strategy.ModelKey, 0, false,
                    $"无终态输出（状态 {executed.Status}{detail}）", executed.Status,
                    executed.InputTokens, executed.OutputTokens);
            }

            return await JudgeAsync(set, evalCase, strategy, executed, ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// LLM-as-judge 打分：以被测策略的模型作为裁判（未单独配置裁判模型时口径一致），
    /// 解析失败按 0 分收敛并保留原始摘要，不使整批失败。
    /// </summary>
    private async Task<AiEvalCaseScore> JudgeAsync(SysAiEvalSet set, SysAiEvalCase evalCase,
        AiEvalStrategy strategy, AiEvalExecutionResult executed, CancellationToken ct)
    {
        var expected = ParseExpected(evalCase.ExpectationJson);
        var request = new AiNodeModelRequest(
            new AiNodeCallContext(0, "eval", set.AgentId, set.AgentVersionId, null, "judge", AiNodeTypes.Llm,
                AiWorkflowRunSources.Automation),
            strategy.ModelKey,
            JudgeSystemInstruction,
            [new AiNodeChatMessage("user", BuildJudgePrompt(expected, executed.Content!))],
            Parameters: null,
            StructuredOutput: null,
            MaxOutputTokens: JudgeMaxOutputTokens);

        (double Score, string Reason) judged;
        try
        {
            var result = await _judgeModel.InvokeAsync(request, ct).ConfigureAwait(false);
            judged = ParseJudgeResult(result.Content);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            judged = (0, $"评判调用失败：{Truncate(ex.Message, 200)}");
        }

        return new AiEvalCaseScore(evalCase.Id, strategy.Label, strategy.ModelKey, judged.Score,
            judged.Score >= evalCase.Threshold, judged.Reason, executed.Status,
            executed.InputTokens, executed.OutputTokens);
    }

    private static (double Score, string Reason) ParseJudgeResult(string? content)
    {
        if (!string.IsNullOrWhiteSpace(content))
        {
            try
            {
                using var document = JsonDocument.Parse(content);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("score", out var scoreElement)
                    && scoreElement.TryGetDouble(out var score))
                {
                    var reason = document.RootElement.TryGetProperty("reason", out var reasonElement)
                        && reasonElement.ValueKind == JsonValueKind.String
                            ? reasonElement.GetString() ?? string.Empty
                            : string.Empty;
                    return (Math.Clamp(score, 0, 1),
                        Truncate(string.IsNullOrWhiteSpace(reason) ? "裁判未给出理由" : reason, 500));
                }
            }
            catch (JsonException)
            {
                // 落到正则兜底：模型常在 JSON 外裹解释性文字
            }

            var match = ScorePattern.Match(content);
            if (match.Success
                && double.TryParse(match.Value.Split(':').Last(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                return (Math.Clamp(parsed, 0, 1), Truncate(content, 500));
            }
        }

        return (0, $"评判输出无法解析为分数：{Truncate(content ?? string.Empty, 120)}");
    }

    private static string BuildJudgePrompt(string expected, string actual)
    {
        var expectation = string.IsNullOrWhiteSpace(expected) ? "（无显式期望，按回答本身质量评分）" : expected;
        return "【期望输出】\n" + expectation + "\n\n【实际输出】\n" + actual
               + "\n\n请只输出 JSON：score 为 0.0~1.0 的数字，reason 为简短中文理由。";
    }

    private static AiEvalCaseInput ParseInput(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var query = root.TryGetProperty("query", out var queryElement)
                && queryElement.ValueKind == JsonValueKind.String
                    ? queryElement.GetString() ?? string.Empty
                    : string.Empty;
            var variables = root.TryGetProperty("variables", out var variablesElement)
                && variablesElement.ValueKind == JsonValueKind.Object
                    ? variablesElement.Clone()
                    : JsonElementParse("{}");
            var sourceRunId = root.TryGetProperty("sourceRunId", out var runElement)
                && runElement.ValueKind == JsonValueKind.Number
                && runElement.TryGetInt64(out var runId)
                    ? (long?)runId
                    : null;
            return new AiEvalCaseInput(query, variables, sourceRunId);
        }
        catch (JsonException)
        {
            return new AiEvalCaseInput(string.Empty, JsonElementParse("{}"));
        }
    }

    private static string ParseExpected(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("expected", out var expected)
                && expected.ValueKind == JsonValueKind.String
                    ? expected.GetString() ?? string.Empty
                    : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private async Task<SysAiEvalCase> BuildCaseFromRunAsync(long setId, long runId, double threshold,
        CancellationToken ct)
    {
        var timeline = await _events.ListByRunAsync(runId, ct).ConfigureAwait(false);
        var expected = ExtractTerminalContent(timeline);

        var checkpointList = await _checkpoints.ListByRunAsync(runId, ct).ConfigureAwait(false);
        var canvas = checkpointList.Count == 0 ? null : TryRestore(checkpointList[0].StateJson);
        var query = canvas?.Query ?? string.Empty;

        return new SysAiEvalCase
        {
            SetId = setId,
            Title = BuildTitle(query, runId),
            InputJson = SerializeInput(canvas, runId),
            ExpectationJson = JsonSerializer.Serialize(new { expected }, JsonDefaults.Storage),
            SourceRunId = runId,
            Threshold = threshold,
        };
    }

    private static string BuildTitle(string query, long runId)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return $"轨迹 {runId}";
        }

        var singleLine = query.ReplaceLineEndings(" ").Replace('\n', ' ').Replace('\r', ' ');
        return Truncate(singleLine.Length <= SysAiEvalCase.TitleMaxLength
            ? singleLine
            : singleLine[..SysAiEvalCase.TitleMaxLength] + "…", SysAiEvalCase.TitleMaxLength + 1);
    }

    /// <summary>
    /// 从时间线提取期望输出：优先取终端节点输出，其次最后完成的节点；脏载荷跳过不影响其余轨迹。
    /// </summary>
    private static string ExtractTerminalContent(IReadOnlyList<AiExecutionEventRow> timeline)
    {
        string? terminal = null;
        string? last = null;
        foreach (var row in timeline.Where(static row => row.EventType == AiExecutionEventTypes.NodeFinished)
                     .OrderBy(static row => row.Seq))
        {
            if (string.IsNullOrEmpty(row.NodeId) || string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(row.PayloadJson);
                var root = document.RootElement;
                var content = root.TryGetProperty("content", out var contentElement)
                    && contentElement.ValueKind == JsonValueKind.String
                        ? contentElement.GetString() ?? string.Empty
                        : string.Empty;
                last = content;
                if (root.TryGetProperty("terminal", out var terminalElement)
                    && terminalElement.ValueKind == JsonValueKind.True)
                {
                    terminal = content;
                }
            }
            catch (JsonException)
            {
                // 单条脏载荷不影响其余轨迹提取
            }
        }

        return terminal ?? last ?? string.Empty;
    }

    private static string SerializeInput(AiCanvasState? canvas, long runId)
    {
        var variables = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (canvas is not null)
        {
            foreach (var pair in canvas.Variables)
            {
                if (pair.Key.StartsWith("variables:", StringComparison.Ordinal))
                {
                    variables[pair.Key["variables:".Length..]] = JsonElementToObject(pair.Value);
                }
            }
        }

        var payload = new
        {
            query = canvas?.Query ?? string.Empty,
            variables,
            // 来源轨迹：执行适配器据此重建工具冻结表（FR-F.5 离线只读）
            sourceRunId = (long?)runId,
        };
        return JsonSerializer.Serialize(payload, JsonDefaults.Storage);
    }

    private static object? JsonElementToObject(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var longValue) ? (object)longValue : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => element.GetRawText(),
    };

    private static AiCanvasState? TryRestore(string stateJson)
    {
        try
        {
            return AiCanvasState.Restore(stateJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static AiEvalReport BuildReport(long evalSetId, IReadOnlyList<AiEvalCaseScore> scores,
        DateTime finishedAtUtc)
    {
        var strategies = scores
            .GroupBy(static score => score.StrategyLabel, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Select(static group =>
            {
                var items = group.ToList();
                return new AiEvalStrategyReport(
                    group.Key,
                    items[0].ModelKey,
                    items.Count,
                    items.Count(static item => item.Passed),
                    items.Count == 0 ? 0 : items.Average(static item => item.Score),
                    items.Sum(static item => item.InputTokens),
                    items.Sum(static item => item.OutputTokens));
            })
            .ToList();

        return new AiEvalReport(evalSetId, finishedAtUtc, strategies,
            scores.OrderBy(static score => score.CaseId)
                .ThenBy(static score => score.StrategyLabel, StringComparer.Ordinal)
                .ToList());
    }

    private static JsonElement JsonElementParse(string raw)
    {
        using var document = JsonDocument.Parse(raw);
        return document.RootElement.Clone();
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "评测批跑收口 CAS 未命中（已被接管或已收口）：runId={RunId}")]
        public static partial void LogEvalCompleteConflict(ILogger logger, long runId);
    }

    [GeneratedRegex("\"score\"\\s*:\\s*(?:0?\\.\\d+|1(?:\\.0+)?|0)", RegexOptions.CultureInvariant)]
    private static partial Regex GetScorePattern();
}
