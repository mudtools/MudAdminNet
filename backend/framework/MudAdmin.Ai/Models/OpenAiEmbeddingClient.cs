using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

public sealed partial class OpenAiEmbeddingClient(
    ISysAiModelRepository repository,
    IOptionsMonitor<AiOptions> options,
    ILogger<OpenAiEmbeddingClient> logger) : IEmbeddingClient
{
    public async Task<AiEmbeddingResult> EmbedAsync(string modelKey, IReadOnlyList<string> inputs,
        CancellationToken ct = default)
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
        var client = AiModelConnection.Create(descriptor, options.CurrentValue);
        var response = await client.GetEmbeddingClient(model.ModelName)
            .GenerateEmbeddingsAsync(inputs, options: null, ct);
        var vectors = response.Value.Select(item => item.ToFloats()).ToList();
        if (vectors.Count != inputs.Count || vectors.Any(vector => vector.Length != model.Dimension.Value))
        {
            throw new ServiceException($"Embedding 模型「{modelKey}」返回的向量数量或维度与配置不一致");
        }

        Log.LogEmbeddingCreated(logger, model.ModelKey, inputs.Count, model.Dimension.Value);
        return new AiEmbeddingResult(model.ModelKey, model.Dimension.Value, vectors);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 模型 {ModelKey} 已生成 {Count} 条 {Dimension} 维向量")]
        public static partial void LogEmbeddingCreated(ILogger logger, string? modelKey, int count, int dimension);
    }
}
