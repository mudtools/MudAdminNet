namespace MudAdmin.Api.Contracts.Ai;

/// <summary>一批文本的向量化结果；所有向量维度必须一致</summary>
public sealed record AiEmbeddingResult(
    string ModelKey,
    int Dimension,
    IReadOnlyList<ReadOnlyMemory<float>> Vectors);

/// <summary>Embedding 协议端口；不得用 IChatClient 冒充向量客户端</summary>
public interface IEmbeddingClient
{
    /// <summary>
    /// 批量向量化；<paramref name="usage"/> 非空时按场景记录用量（缓存命中不产生调用，由实现侧保证只记真实上游调用）。
    /// </summary>
    Task<AiEmbeddingResult> EmbedAsync(string modelKey, IReadOnlyList<string> inputs,
        CancellationToken ct = default, AiUsageContext? usage = null);
}
