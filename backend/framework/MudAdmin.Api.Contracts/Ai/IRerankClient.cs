namespace MudAdmin.Api.Contracts.Ai;

/// <summary>单条重排结果；<paramref name="Index"/> 是候选文档在入参中的下标</summary>
public sealed record AiRerankItem(int Index, double Score);

/// <summary>重排结果；只包含上游实际返回的候选，调用方需自行补齐缺失项</summary>
public sealed record AiRerankResult(IReadOnlyList<AiRerankItem> Items);

/// <summary>
/// Rerank 协议端口（Cohere / Jina / TEI 等 OpenAI 兼容 <c>/rerank</c> 接口）。
/// 与 <see cref="IEmbeddingClient"/> 分离：重排模型只接受 query + documents，不产出向量。
/// </summary>
public interface IRerankClient
{
    /// <summary>
    /// 对候选文档重排；<paramref name="modelKey"/> 必须指向模型管理中类型为 Rerank 且已启用的模型。
    /// 调用失败向上抛出，由检索器决定是否降级为原顺序。
    /// <paramref name="usage"/> 非空时按场景记录用量。
    /// </summary>
    Task<AiRerankResult> RerankAsync(string modelKey, string query, IReadOnlyList<string> documents,
        int topN, CancellationToken ct = default, AiUsageContext? usage = null);
}
