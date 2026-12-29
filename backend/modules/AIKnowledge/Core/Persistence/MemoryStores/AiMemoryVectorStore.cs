using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.MemoryStores;

/// <summary>
/// 记忆向量后端：单集合 <c>{CollectionPrefix}_memory</c>，payload 带
/// <c>user_id</c>/<c>agent_id</c>，召回按归属过滤。与知识库向量端口
/// （<see cref="IVectorStore"/>）分离：知识库 payload 固定 knowledge/document/chunk 三段，
/// 无法表达记忆的归属维度，混用会让两条链路的索引与清理互相污染。
/// </summary>
public sealed class AiMemoryVectorStore(
    IOptions<AiVectorStoreOptions> options,
    IOutboundHttpClient outboundHttp) : IAiMemoryVectorStore
{
    private readonly IAiMemoryVectorStore _inner = options.Value.Provider switch
    {
        AiVectorStoreOptions.PgVector => new PgVectorMemoryStore(options),
        AiVectorStoreOptions.Qdrant => new QdrantMemoryStore(options, outboundHttp),
        _ => new BuiltInMemoryStore()
    };

    public string Provider => _inner.Provider;

    public Task EnsureCollectionAsync(int dimension, CancellationToken ct = default)
        => _inner.EnsureCollectionAsync(dimension, ct);

    public Task UpsertAsync(IReadOnlyList<AiMemoryVectorRecord> records, CancellationToken ct = default)
        => _inner.UpsertAsync(records, ct);

    public Task DeleteAsync(IReadOnlyList<string> pointIds, CancellationToken ct = default)
        => _inner.DeleteAsync(pointIds, ct);

    public Task<IReadOnlyList<AiMemoryVectorMatch>> SearchAsync(ReadOnlyMemory<float> query, int topK,
        AiMemoryVectorFilter filter, CancellationToken ct = default)
        => _inner.SearchAsync(query, topK, filter, ct);
}
