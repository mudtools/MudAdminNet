using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 配额账本：次数 + 输入 token 双维度原子预扣；每跳失败按同口径归还，
/// 成功按上游实返追加输出 token。拒绝不走降级（避免静默换模型）。
/// </summary>
internal sealed partial class AiQuotaLedger(
    IAiQuotaResolver quotaResolver,
    IAiQuotaReserver quotaReserver,
    IAiTokenCounter tokenCounter,
    ICurrentUser currentUser,
    ILogger<AiQuotaLedger> logger) : IAiQuotaLedger
{
    /// <summary>预扣本跳额度；超限抛业务错误并携带可操作文案。</summary>
    public async Task<AiQuotaReservation> ReserveAsync(AiTurnAttemptPlan plan, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? 0;
        var subject = new AiQuotaSubject(userId, currentUser.DeptId, AiTurnToolsetBuilder.RoleIds(currentUser));
        var limit = await quotaResolver.ResolveAsync(subject, plan.Model.ModelKey, false, ct);
        var inputTokens = CountInputTokens(plan);
        var result = await quotaReserver.TryReserveAsync(userId, plan.Model.ModelKey, limit, inputTokens, ct);
        if (!result.Allowed)
        {
            throw new AiChatException(AiChatErrorCodes.QuotaExceeded,
                BuildQuotaRejectedMessage(plan.Model.DisplayName, limit, result.RejectedDimension));
        }

        return new AiQuotaReservation(plan.Model.ModelKey, inputTokens);
    }

    /// <summary>归还本跳及此前跳的预扣（失败调用不计配额；归还失败只告警）。</summary>
    public async Task ReleaseAsync(IReadOnlyList<AiQuotaReservation> reservations, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? 0;
        foreach (var item in reservations)
        {
            try
            {
                await quotaReserver.ReleaseAsync(userId, item.ModelKey, item.InputTokens, ct);
            }
            catch (Exception ex)
            {
                Log.LogQuotaReleaseFailed(logger, ex, userId, item.ModelKey);
            }
        }
    }

    /// <summary>按上游实返追加输出 token（尽力而为，统计失败不影响回复）。</summary>
    public async Task CommitOutputAsync(string modelKey, int outputTokens, CancellationToken ct)
    {
        if (outputTokens <= 0 || string.IsNullOrEmpty(modelKey))
        {
            return;
        }

        var userId = currentUser.UserId ?? 0;
        try
        {
            await quotaReserver.RecordOutputAsync(userId, modelKey, outputTokens, ct);
        }
        catch (Exception ex)
        {
            Log.LogQuotaRecordOutputFailed(logger, ex, userId, modelKey);
        }
    }

    /// <summary>输入 token 预估：与历史裁剪共用 tokenizer；tokenizer 缺失时按启发式保守估算。</summary>
    internal int CountInputTokens(AiTurnAttemptPlan plan)
    {
        var text = string.Join('\n', plan.Messages.Select(message => message.Text ?? string.Empty));
        if (text.Length == 0)
        {
            return 0;
        }

        var counter = tokenCounter;
        return counter is null ? Infrastructure.Abstractions.Text.TokenCounter.Heuristic(text) : counter.Count(text);
    }

    /// <summary>按拒绝维度生成可操作文案（前端只按错误码分流，文案仅服务端日志/调试使用）。</summary>
    internal static string BuildQuotaRejectedMessage(string displayName, AiQuotaLimit limit, string? dimension)
        => dimension is "token"
            ? $"模型「{displayName}」今日 token 已达上限（{limit.TokenLimit}），请明天再试或切换其他模型"
            : $"模型「{displayName}」今日调用次数已达上限（{limit.CallLimit} 次），请明天再试或切换其他模型";

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 配额归还失败（用户 {UserId} / 模型 {ModelKey}）")]
        public static partial void LogQuotaReleaseFailed(ILogger logger, Exception exception, long userId,
            string modelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 输出 token 实记失败（用户 {UserId} / 模型 {ModelKey}），仅影响当日统计口径")]
        public static partial void LogQuotaRecordOutputFailed(ILogger logger, Exception exception, long userId,
            string modelKey);
    }
}
