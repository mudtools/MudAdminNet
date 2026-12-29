using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 库级重排模型保存期校验：与 Embedding 不同，重排没有维度约束；
/// 空值合法（表示关闭），非空时必须存在、已启用且类型为 Rerank。
/// </summary>
internal static class EnsureAiRerankModelAsync
{
    public static async Task InvokeAsync(IAiModelCatalog catalog, string? modelKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return;
        }
        var trimmed = modelKey.Trim();
        var model = await catalog.FindAsync(trimmed, ct);
        if (model is null || !model.Enabled)
        {
            throw new ServiceException($"重排模型'{trimmed}'不存在或未启用");
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Rerank, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("知识库重排只能使用 Rerank 类型模型");
        }
    }
}
