using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

internal static class EnsureAiEmbeddingModelAsync
{
    public static async Task InvokeAsync(IAiModelCatalog catalog, string modelKey, CancellationToken ct)
    {
        var model = await catalog.FindAsync(modelKey, ct);
        if (model is null || !model.Enabled)
        {
            throw new ServiceException($"Embedding 模型'{modelKey}'不存在或未启用");
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Embedding, StringComparison.OrdinalIgnoreCase)
            || model.Dimension is not > 0)
        {
            throw new ServiceException("知识库只能使用已配置维度的 Embedding 模型");
        }
    }
}
