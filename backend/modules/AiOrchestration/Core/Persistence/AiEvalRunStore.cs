using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 评测运行存储（sys_ai_eval_run）：状态迁移一律条件更新，终态不可逆。
/// </summary>
public sealed partial class AiEvalRunStore(
    IFreeSql fsql,
    IIdGenerator idGenerator,
    TimeProvider clock,
    ILogger<AiEvalRunStore> logger) : IAiEvalRunStore
{
    /// <inheritdoc />
    public async Task<SysAiEvalRun?> GetAsync(long runId, CancellationToken ct = default)
    {
        return await fsql.Select<SysAiEvalRun>().Where(run => run.Id == runId)
            .FirstAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SysAiEvalRun> CreateAsync(SysAiEvalRun evalRun, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evalRun);
        if (evalRun.Id == 0)
        {
            evalRun.Id = idGenerator.NextId();
        }

        evalRun.CreateTime ??= clock.GetUtcNow().UtcDateTime;
        evalRun.UpdateTime = clock.GetUtcNow().UtcDateTime;
        await fsql.Insert(evalRun).ExecuteAffrowsAsync(ct).ConfigureAwait(false);
        return evalRun;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SysAiEvalRun>> ListBySetAsync(long evalSetId, int limit,
        CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiEvalRun>()
            .Where(run => run.EvalSetId == evalSetId)
            .OrderByDescending(run => run.CreateTime)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct).ConfigureAwait(false);
        return rows;
    }

    /// <inheritdoc />
    public async Task<bool> TryStartAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
    {
        if (!AiEvalRunStatuses.IsValidTransition(AiEvalRunStatuses.Pending, AiEvalRunStatuses.Running))
        {
            throw new InvalidOperationException("非法的评测运行状态迁移");
        }

        var affected = await fsql.Update<SysAiEvalRun>()
            .Set(run => run.Status, AiEvalRunStatuses.Running)
            .Set(run => run.StartedAt, nowUtc)
            .Set(run => run.UpdateTime, nowUtc)
            .Where(run => run.Id == runId && run.Status == AiEvalRunStatuses.Pending)
            .ExecuteAffrowsAsync(ct).ConfigureAwait(false);
        if (affected == 0)
        {
            Log.LogEvalStartConflict(logger, runId);
        }

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<bool> CompleteAsync(long runId, string status, int totalCases, int passedCases,
        double avgScore, string? reportJson, string? errorCode, string? errorMessage, DateTime finishedAtUtc,
        CancellationToken ct = default)
    {
        if (!AiEvalRunStatuses.IsValidTransition(AiEvalRunStatuses.Running, status))
        {
            throw new InvalidOperationException($"非法的评测运行状态迁移：Running → {status}");
        }

        var message = Clamp(errorMessage, SysAiEvalRun.ErrorMessageMaxLength);
        return await fsql.Update<SysAiEvalRun>()
            .Set(run => run.Status, status)
            .Set(run => run.TotalCases, totalCases)
            .Set(run => run.PassedCases, passedCases)
            .Set(run => run.AvgScore, avgScore)
            .Set(run => run.ReportJson, reportJson)
            .Set(run => run.ErrorCode, errorCode)
            .Set(run => run.ErrorMessage, message)
            .Set(run => run.FinishedAt, finishedAtUtc)
            .Set(run => run.UpdateTime, finishedAtUtc)
            .Where(run => run.Id == runId && run.Status == AiEvalRunStatuses.Running)
            .ExecuteAffrowsAsync(ct).ConfigureAwait(false) > 0;
    }

    private static string? Clamp(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "评测运行开跑 CAS 未命中（已被接管或已收口）：runId={RunId}")]
        public static partial void LogEvalStartConflict(ILogger logger, long runId);
    }
}
