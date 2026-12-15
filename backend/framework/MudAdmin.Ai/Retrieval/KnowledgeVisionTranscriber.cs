using System.Diagnostics;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai;

/// <summary>
/// 索引期视觉转录（docs/需求说明-06-AI知识库.md）：
/// 解析库级模型键（为空取全局默认，优先支持视觉的聊天模型）、校验视觉能力并按日配额预扣，
/// 页面转录复用 <see cref="IPdfPageVisionTranscriber"/>。
/// <para>
/// 任何未配置/失败/零产出都返回失败结果并归还配额，由索引器降级为保留不可读页；
/// 仅用户取消时上抛 <see cref="OperationCanceledException"/>。
/// </para>
/// </summary>
public sealed partial class KnowledgeVisionTranscriber(
    IAiModelRegistry modelRegistry,
    IPdfPageVisionTranscriber visionTranscriber,
    ILogger<KnowledgeVisionTranscriber> logger,
    IAiQuotaReserver? quotaReserver = null,
    IAiUsageRecorder? usageRecorder = null) : IAiKnowledgeVisionTranscriber
{
    public async Task<AiVisionTranscriptionResult> TranscribeAsync(long userId, string? modelKey, string fileName,
        IReadOnlyList<DocumentPageImage> pages, CancellationToken ct = default)
    {
        if (pages.Count == 0)
        {
            return AiVisionTranscriptionResult.Fail("没有可转录的页面");
        }

        var chatModels = (await modelRegistry.ListEnabledAsync(ct))
            .Where(model => model.ModelType == AiModelTypes.Chat)
            .ToArray();
        AiModelDescriptor? model;
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            // 缺省用全局默认；默认模型不支持视觉时退到任一可用的视觉模型，
            // 避免「模型都配了却一页不改」的静默失效。
            model = chatModels.FirstOrDefault(candidate => candidate.IsDefault && candidate.SupportsVision)
                    ?? chatModels.FirstOrDefault(candidate => candidate.SupportsVision);
            if (model is null)
            {
                Log.ModelMissing(logger);
                return AiVisionTranscriptionResult.Fail("未配置支持视觉的聊天模型，已跳过视觉转录");
            }
        }
        else
        {
            var key = modelKey.Trim();
            model = chatModels.FirstOrDefault(candidate =>
                string.Equals(candidate.ModelKey, key, StringComparison.Ordinal));
            if (model is null)
            {
                Log.ModelUnavailable(logger, key);
                return AiVisionTranscriptionResult.Fail($"视觉模型「{key}」未启用，已跳过视觉转录");
            }
            if (!model.SupportsVision)
            {
                Log.ModelNotVision(logger, key);
                return AiVisionTranscriptionResult.Fail($"模型「{key}」不支持视觉输入，已跳过视觉转录");
            }
        }

        var reserved = false;
        if (quotaReserver is not null && model.DailyQuota > 0)
        {
            if (!await quotaReserver.TryReserveAsync(userId, model.ModelKey, model.DailyQuota, ct))
            {
                return AiVisionTranscriptionResult.Fail("模型配额不足，已跳过视觉转录");
            }
            reserved = true;
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var text = await visionTranscriber.TranscribeAsync(model, fileName, pages, ct);
            if (string.IsNullOrWhiteSpace(text))
            {
                if (reserved)
                {
                    await ReleaseAsync(userId, model.ModelKey);
                }
                // 底层转录端口不回传 token，统一按 0 记；零产出仍算一次失败调用
                await RecordAsync(userId, model, startedAt, 0, 0, success: false);
                return AiVisionTranscriptionResult.Fail($"视觉模型「{model.ModelKey}」未返回转录文本");
            }
            await RecordAsync(userId, model, startedAt, 0, 0, success: true);
            return new AiVisionTranscriptionResult(text, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (reserved)
            {
                await ReleaseAsync(userId, model.ModelKey);
            }
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (reserved)
            {
                await ReleaseAsync(userId, model.ModelKey);
            }
            await RecordAsync(userId, model, startedAt, 0, 0, success: false);
            Log.TranscriptionFailed(logger, model.ModelKey, exception);
            return AiVisionTranscriptionResult.Fail(
                $"视觉模型「{model.ModelKey}」调用失败，已保留本地识别结果");
        }
    }

    /// <summary>按索引场景记一行（下游不回传 token，恒为 0）；写失败只告警，不影响转录结果。</summary>
    private Task RecordAsync(long userId, AiModelDescriptor model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.Index,
                startedAt, input, output, success, CancellationToken.None);

    /// <summary>配额只计真正产出的调用：失败/零产出必须归还，归还失败不影响索引主流程。</summary>
    private async Task ReleaseAsync(long userId, string modelKey)
    {
        if (quotaReserver is null)
        {
            return;
        }

        try
        {
            await quotaReserver.ReleaseAsync(userId, modelKey, CancellationToken.None);
        }
        catch
        {
            // Redis 抖动时以配额服务自身的重试口径为准。
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "未配置支持视觉的聊天模型，跳过视觉转录")]
        public static partial void ModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "库级视觉模型 {ModelKey} 未启用，跳过视觉转录")]
        public static partial void ModelUnavailable(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "模型 {ModelKey} 不支持视觉输入，跳过视觉转录")]
        public static partial void ModelNotVision(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "视觉转录失败（模型 {ModelKey}），保留本地识别结果")]
        public static partial void TranscriptionFailed(ILogger logger, string modelKey, Exception exception);
    }
}
