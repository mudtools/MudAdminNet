namespace MudAdmin.Api.Contracts.Ai;

/// <summary>一批文本的向量化结果；所有向量维度必须一致</summary>
public sealed record AiEmbeddingResult(
    string ModelKey,
    int Dimension,
    IReadOnlyList<ReadOnlyMemory<float>> Vectors);

/// <summary>Embedding 协议端口；不得用 IChatClient 冒充向量客户端</summary>
public interface IEmbeddingClient
{
    Task<AiEmbeddingResult> EmbedAsync(string modelKey, IReadOnlyList<string> inputs,
        CancellationToken ct = default);
}
