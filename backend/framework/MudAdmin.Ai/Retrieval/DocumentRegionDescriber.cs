using System.Diagnostics;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Ai.Usage;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai;

/// <summary>
/// 区域语义描述：把纯图形/表格/印章区域的裁剪图交给视觉模型，
/// 产出一句中文语义描述，供索引侧建"语义占位块"。
/// <para>
/// 与 <see cref="KnowledgeVisionTranscriber"/> 同风格：库级/全局模型键解析、视觉能力校验、按日配额预扣；
/// 未配置/失败/零产出返回 null（并归还当次预扣），成功调用正常占用每日配额，由抽取器降级为保留区域 section，绝不阻断索引。
/// </para>
/// <para>
/// <b>不计入会话链路</b>：只做索引期内部调用，<em>归因到系统账号</em>（<see cref="long"/> 0）并按索引场景落一行用量；
/// 与配额预扣同口径，成本可归集但无法落到具体用户。
/// </para>
/// </summary>
public sealed partial class DocumentRegionDescriber(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    ILogger<DocumentRegionDescriber> logger,
    IAiQuotaReserver? quotaReserver = null,
    IAiUsageRecorder? usageRecorder = null) : IDocumentRegionDescriber
{
    private const int MaxOutputTokens = 384;

    private const string SystemInstruction =
        "你是文档版面理解助手：只描述给定区域图像的内容与用途，不编造看不见的信息。";

    /// <inheritdoc />
    public async Task<string?> DescribeAsync(ReadOnlyMemory<byte> regionImage, string? modelKey,
        string? hint = null, CancellationToken ct = default)
    {
        if (regionImage.IsEmpty)
        {
            return null;
        }

        var chatModels = (await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false))
            .Where(model => model.ModelType == AiModelTypes.Chat && model.SupportsVision)
            .ToArray();
        AiModelDescriptor? model;
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            // 缺省取全局默认；默认模型不支持视觉时退到任一可用视觉模型（避免"配了却不用"的静默失效）。
            model = chatModels.FirstOrDefault(candidate => candidate.IsDefault)
                    ?? chatModels.FirstOrDefault();
            if (model is null)
            {
                Log.ModelMissing(logger);
                return null;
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
                return null;
            }
        }

        var reserved = false;
        if (quotaReserver is not null && model.DailyQuota > 0)
        {
            if (!await quotaReserver.TryReserveAsync(0, model.ModelKey, model.DailyQuota, ct).ConfigureAwait(false))
            {
                return null;
            }

            reserved = true;
        }

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, model.TimeoutSeconds)));

            var contents = new List<AIContent>
            {
                new TextContent(BuildInstruction(hint)),
                new DataContent(regionImage.ToArray(), "image/png")
            };
            var response = await clientProvider.GetClient(model)
                .GetResponseAsync([new ChatMessage(ChatRole.System, SystemInstruction),
                    new ChatMessage(ChatRole.User, contents)],
                    new ChatOptions { MaxOutputTokens = MaxOutputTokens }, timeout.Token)
                .ConfigureAwait(false);
            var text = response.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                // 零产出与对话口径一致：归还当次预扣并按失败记账
                if (reserved)
                {
                    await ReleaseAsync(model.ModelKey);
                }
                await RecordAsync(model, startedAt, 0, 0, success: false);
                return null;
            }

            var (input, output) = AiResponseUsage.Read(response);
            await RecordAsync(model, startedAt, input, output, success: true);
            return text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 单次超时：模型侧已消耗（多半没产出），归还预扣并按失败记一行
            if (reserved)
            {
                await ReleaseAsync(model.ModelKey);
            }
            await RecordAsync(model, startedAt, 0, 0, success: false);
            Log.DescribeTimeout(logger, model.ModelKey);
            return null;
        }
        catch (OperationCanceledException)
        {
            // 调用方主动取消：只归还当次预扣，不落失败行
            if (reserved)
            {
                await ReleaseAsync(model.ModelKey);
            }
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (reserved)
            {
                await ReleaseAsync(model.ModelKey);
            }
            await RecordAsync(model, startedAt, 0, 0, success: false);
            Log.DescribeFailed(logger, model.ModelKey, exception);
            return null;
        }
    }

    private static string BuildInstruction(string? hint)
    {
        var type = string.IsNullOrWhiteSpace(hint) ? "该区域" : $"这个「{hint}」区域";
        return $"""
                下面是文档中{type}的裁剪图，通常是因为它内部没有可提取的文字（纯图形、空表、印章等）。
                要求：
                1. 用一句中文说明它的内容/用途（如“某系统架构图，展示…”）；
                2. 图中可辨认的关键文字请原样写入（最多列 5 项）；
                3. 不要写开场白、不要解释任务、不要补充图中不存在的信息；
                4. 确实无法判断时只输出“无法识别”。
                """;
    }

    /// <summary>按索引场景记一行（无文档归属人，userId 固定 0）；写失败只告警，不阻断抽取。</summary>
    private Task RecordAsync(AiModelDescriptor model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(0, model.ModelKey, model.ModelName, AiUsageScenes.Index,
                startedAt, input, output, success, CancellationToken.None);

    /// <summary>配额只计真正产出的调用；归还失败不影响主流程。</summary>
    private async Task ReleaseAsync(string modelKey)
    {
        if (quotaReserver is null)
        {
            return;
        }

        try
        {
            await quotaReserver.ReleaseAsync(0, modelKey, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Redis 抖动时以配额服务自身的重试口径为准。
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "未配置支持视觉的聊天模型，跳过区域语义描述")]
        public static partial void ModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "区域描述模型 {ModelKey} 未启用或不支持视觉，跳过")]
        public static partial void ModelUnavailable(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "区域语义描述超时（模型 {ModelKey}）")]
        public static partial void DescribeTimeout(ILogger logger, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "区域语义描述失败（模型 {ModelKey}）")]
        public static partial void DescribeFailed(ILogger logger, string modelKey, Exception exception);
    }
}
