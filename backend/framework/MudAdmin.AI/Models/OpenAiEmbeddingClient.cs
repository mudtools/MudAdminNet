using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Models;

public sealed partial class OpenAiEmbeddingClient(
    ISysAiModelRepository repository,
    IOptionsMonitor<AiOptions> options,
    IOutboundHttpClient outboundHttp,
    ILogger<OpenAiEmbeddingClient> logger,
    IAiUsageRecorder? usageRecorder = null) : IEmbeddingClient
{
    /// <summary>
    /// 生成向量；传入用量上下文时按该场景（索引/检索/记忆）落一行，未传则不记账（连通性探测等旁路）。
    /// Embedding 上游不回传 token，恒记 0。
    /// </summary>
    public async Task<AiEmbeddingResult> EmbedAsync(string modelKey, IReadOnlyList<string> inputs,
        AiUsageContext? usage = null, CancellationToken ct = default)
    {
        if (inputs.Count == 0)
        {
            throw new DomainException("向量化文本不能为空");
        }

        var model = await repository.GetByKeyAsync(modelKey, ct)
                     ?? throw new ServiceException($"Embedding 模型「{modelKey}」不存在");
        if (!string.Equals(model.ModelType, AiModelTypes.Embedding, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(model.Status, "0", StringComparison.Ordinal))
        {
            throw new ServiceException($"Embedding 模型「{modelKey}」不可用或类型不正确");
        }
        if (model.Dimension is not > 0)
        {
            throw new ServiceException($"Embedding 模型「{modelKey}」未配置有效维度");
        }

        var descriptor = AiModelRegistry.ToDescriptor(model);
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var client = AiModelConnection.Create(descriptor, options.CurrentValue,
                outboundHttp.CreateClient(OutboundClientKeys.AiModel));
            var response = await client.GetEmbeddingClient(model.ModelName)
                .GenerateEmbeddingsAsync(inputs, options: null, ct);
            var vectors = response.Value.Select(item => item.ToFloats()).ToList();
            if (vectors.Count != inputs.Count || vectors.Any(vector => vector.Length != model.Dimension.Value))
            {
                throw new ServiceException($"Embedding 模型「{modelKey}」返回的向量数量或维度与配置不一致");
            }

            await RecordAsync(usage, model, startedAt, success: true);
            Log.LogEmbeddingCreated(logger, model.ModelKey, inputs.Count, model.Dimension.Value);
            return new AiEmbeddingResult(model.ModelKey, model.Dimension.Value, vectors);
        }
        catch
        {
            // 调用方主动取消不落失败行；其余异常按失败计（上游已消耗，token 不可得仍记 0）
            if (!ct.IsCancellationRequested)
            {
                await RecordAsync(usage, model, startedAt, success: false);
            }
            throw;
        }
    }

    /// <summary>按用量上下文携带的场景记一行（未传上下文不记）；写失败只告警，不影响向量化。</summary>
    private Task RecordAsync(AiUsageContext? usage, SysAiModel model, long startedAt, bool success)
        => usage is null || usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(usage.UserId, model.ModelKey, model.ModelName, usage.Scene,
                startedAt, 0, 0, success, CancellationToken.None);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 模型 {ModelKey} 已生成 {Count} 条 {Dimension} 维向量")]
        public static partial void LogEmbeddingCreated(ILogger logger, string? modelKey, int count, int dimension);
    }
}
