using System.Diagnostics;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai.Usage;

/// <summary>
/// 非对话模型调用的用量记录：尽力而为，写失败只告警，绝不影响索引/检索结果。
/// <para>失败行 token 一律记 0（上游未产生计费调用）；空场景按对话归并。</para>
/// </summary>
public sealed partial class AiUsageRecorder(
    IAiUsageStore usageStore,
    ILogger<AiUsageRecorder> logger) : IAiUsageRecorder
{
    public async Task RecordAsync(long userId, string modelKey, string? modelName, string scene,
        long startedAtTimestamp, int inputTokens, int outputTokens, bool success,
        CancellationToken ct = default)
    {
        var resolvedScene = string.IsNullOrWhiteSpace(scene) ? AiUsageScenes.Chat : scene;
        try
        {
            await usageStore.RecordAsync(new AiUsageEntry(
                userId,
                modelKey,
                modelName,
                SessionId: null,
                DegradedFrom: null,
                success ? inputTokens : 0,
                success ? outputTokens : 0,
                (int)Stopwatch.GetElapsedTime(startedAtTimestamp).TotalMilliseconds,
                success,
                Stream: false,
                Scene: resolvedScene), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogRecordFailed(logger, ex, modelKey, resolvedScene);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 用量记录写入失败（模型 {ModelKey}，场景 {Scene}），不影响主流程")]
        public static partial void LogRecordFailed(ILogger logger, Exception exception,
            string? modelKey, string? scene);
    }
}
