using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>模型目录的纯读投影；不包含端点、密钥等连接信息</summary>
public sealed record AiModelCatalogItem(
    long Id,
    string ModelKey,
    string DisplayName,
    string ModelType,
    bool IsDefault,
    bool Enabled,
    int TimeoutSeconds,
    int? Dimension,
    double? Temperature = null,
    double? TopP = null,
    int? MaxOutputTokens = null,
    bool SupportsVision = false);

/// <summary>供知识模块与执行端读取模型类型/默认/维度，不依赖聊天运行时注册表</summary>
public interface IAiModelCatalog
{
    Task<AiModelCatalogItem?> FindAsync(string modelKey, CancellationToken ct = default);

    Task<IReadOnlyList<AiModelCatalogItem>> ListAsync(IReadOnlyCollection<string> modelKeys,
        CancellationToken ct = default);

    Task<AiModelCatalogItem?> GetDefaultAsync(string modelType, CancellationToken ct = default);

    Task<PageResult<AiModelCatalogItem>> PageAsync(PageQuery query, string? modelType, CancellationToken ct = default);
}
