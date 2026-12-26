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
    bool SupportsVision = false,
    /// <summary>是否允许挂载工具（Chat 且能力位 Y）；发布体检据此核对 Agent/Tool 节点声明</summary>
    bool SupportsTools = false,
    /// <summary>是否支持结构化 JSON 输出（Chat 且能力位 Y）；发布体检据此核对 LLM/Agent 节点声明</summary>
    bool SupportsStructuredOutput = false,
    /// <summary>是否支持推理档位/思考输出（Chat 且能力位 Y）；发布体检据此核对 LLM 节点声明</summary>
    bool SupportsReasoning = false,
    /// <summary>分词资产标识（仅 Embedding）；空表示只用内置编码</summary>
    string? TokenizerAssetId = null,
    /// <summary>Embedding 输入窗口 token 上限（未配置为 null，运行时按 provider 约定解析）</summary>
    int? MaxTokens = null,
    /// <summary>Embedding 单批最大条数（未配置为 null，运行时回退全局批量）</summary>
    int? BatchSize = null);

/// <summary>供知识模块与执行端读取模型类型/默认/维度，不依赖聊天运行时注册表</summary>
public interface IAiModelCatalog
{
    Task<AiModelCatalogItem?> FindAsync(string modelKey, CancellationToken ct = default);

    Task<IReadOnlyList<AiModelCatalogItem>> ListAsync(IReadOnlyCollection<string> modelKeys,
        CancellationToken ct = default);

    Task<AiModelCatalogItem?> GetDefaultAsync(string modelType, CancellationToken ct = default);

    Task<PageResult<AiModelCatalogItem>> PageAsync(PageQuery query, string? modelType, CancellationToken ct = default);
}
