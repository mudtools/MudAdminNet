using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai.Memory;

/// <summary>
/// 记忆向量生成：复用 <see cref="IEmbeddingClient"/> 与默认 Embedding 模型
/// （优先 <c>is_default=Y</c>，否则取第一个启用的 Embedding 模型）。
/// 无可用模型、调用失败或超时一律返回 null，由记忆写入/召回退化为关键词通道。
/// </summary>
public sealed partial class AiMemoryEmbeddingProvider(
    IAiModelRegistry modelRegistry,
    IEmbeddingClient embeddingClient,
    ILogger<AiMemoryEmbeddingProvider> logger) : IAiMemoryEmbeddingProvider
{
    private static readonly JsonSerializerOptions SerializerOptions = JsonDefaults.Web;

    public async Task<string?> TryEmbedAsync(string content, CancellationToken ct = default,
        AiUsageContext? usage = null)
    {
        var vector = await TryEmbedCoreAsync(content, ct, usage);
        return vector is null ? null : JsonSerializer.Serialize(vector, SerializerOptions);
    }

    public async Task<IReadOnlyList<float>?> TryEmbedQueryAsync(string query, CancellationToken ct = default,
        AiUsageContext? usage = null)
        => await TryEmbedCoreAsync(query, ct, usage);

    private async Task<float[]?> TryEmbedCoreAsync(string text, CancellationToken ct, AiUsageContext? usage)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            var model = await ResolveEmbeddingModelAsync(ct);
            if (model is null)
            {
                return null;
            }

            var result = await embeddingClient.EmbedAsync(model.ModelKey, [text], ct, usage);
            return result.Vectors.Count > 0 ? result.Vectors[0].ToArray() : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 调用方超时：记忆是旁路增强，按"无向量"继续
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogEmbeddingFailed(logger, ex);
            return null;
        }
    }

    private async Task<AiModelDescriptor?> ResolveEmbeddingModelAsync(CancellationToken ct)
    {
        var models = await modelRegistry.ListEnabledAsync(ct);
        return models.FirstOrDefault(model =>
                   string.Equals(model.ModelType, AiModelTypes.Embedding, StringComparison.OrdinalIgnoreCase)
                   && model.IsDefault)
               ?? models.FirstOrDefault(model =>
                   string.Equals(model.ModelType, AiModelTypes.Embedding, StringComparison.OrdinalIgnoreCase));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "记忆向量生成失败，本次退化为关键词匹配")]
        public static partial void LogEmbeddingFailed(ILogger logger, Exception exception);
    }
}
