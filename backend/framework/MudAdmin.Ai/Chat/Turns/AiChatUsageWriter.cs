using System.Diagnostics;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai.Chat.Turns;

/// <summary>
/// 用量行写入：一行一请求，<see cref="AiUsageEntry.ModelKey"/> 为实际服务模型；
/// 父子轮归因字段随计划传入。失败只告警，绝不影响已生成回复。
/// </summary>
internal sealed partial class AiChatUsageWriter(
    IAiUsageStore usageStore,
    ICurrentUser currentUser,
    ILogger<AiChatUsageWriter> logger) : IAiChatUsageWriter
{
    public async Task WriteAsync(AiTurnAttemptPlan plan, bool success, bool stream, long startedAt, int inputTokens,
        int outputTokens, string? degradedFrom, CancellationToken ct)
    {
        try
        {
            await usageStore.RecordAsync(new AiUsageEntry(
                currentUser.UserId ?? 0,
                currentUser.DeptId,
                plan.Model.ModelKey,
                plan.Model.ModelName,
                plan.Preparation.SessionId,
                degradedFrom,
                inputTokens,
                outputTokens,
                (int)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                success,
                stream,
                plan.Call.TurnId,
                plan.Call.ParentTurnId,
                plan.Call.SubAgentId,
                plan.Call.Depth), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogUsageRecordFailed(logger, ex, plan.Preparation.SessionId, plan.Model.ModelKey);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "写入 AI 用量记录失败（sessionId={SessionId}, modelKey={ModelKey}）")]
        public static partial void LogUsageRecordFailed(ILogger logger, Exception exception, string? sessionId,
            string? modelKey);
    }
}
