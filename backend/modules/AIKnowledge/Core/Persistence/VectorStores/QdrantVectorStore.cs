using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;

public sealed class QdrantVectorStore(
    IOptions<AiVectorStoreOptions> options,
    IOutboundHttpClient outboundHttp) : IVectorStore
{
    public string Provider => AiVectorStoreOptions.Qdrant;

    public async Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default)
    {
        EnsureConfigured();
        AiVectorCodec.ValidateCollection(collection.Name, collection.Dimension);
        if (!string.Equals(collection.Distance, "Cosine", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Qdrant 集合距离算法必须为 Cosine");
        }
        var client = QdrantVectorHttpClient.CreateClient(outboundHttp);
        var collectionUri = QdrantVectorHttpClient.CollectionUri(options.Value, collection.Name);
        using var response = await client.SendAsync(
            QdrantVectorHttpClient.CreateRequest(options.Value, HttpMethod.Get, collectionUri), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            using var created = await QdrantVectorHttpClient.SendJsonAsync(client, options.Value,
                HttpMethod.Put, collectionUri, new
                {
                    vectors = new { size = collection.Dimension, distance = "Cosine" }
                }, ct);
            QdrantVectorHttpClient.EnsureSuccess(created, "创建 Qdrant 集合失败");
            return;
        }
        QdrantVectorHttpClient.EnsureSuccess(response, "读取 Qdrant 集合失败");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var vectors = document.RootElement.GetProperty("result").GetProperty("config")
            .GetProperty("params").GetProperty("vectors");
        var dimension = vectors.GetProperty("size").GetInt32();
        var distance = vectors.GetProperty("distance").GetString();
        if (dimension != collection.Dimension || !string.Equals(distance, "Cosine", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Qdrant 已存在集合的维度或距离算法与索引目标不一致");
        }
    }

    public async Task UpsertAsync(string collection, IReadOnlyList<AiVectorRecord> records,
        CancellationToken ct = default)
    {
        EnsureConfigured();
        if (records.Count == 0)
        {
            return;
        }
        AiVectorCodec.ValidateCollection(collection, records[0].Vector.Length);
        var dimension = records[0].Vector.Length;
        if (records.Any(record => record.Vector.Length != dimension))
        {
            throw new InvalidOperationException("同一 Qdrant 集合中的向量维度不一致");
        }
        var client = QdrantVectorHttpClient.CreateClient(outboundHttp);
        foreach (var batch in records.Chunk(256))
        {
            var points = batch.Select(record =>
            {
                AiVectorCodec.Validate(record.Vector, dimension);
                return new
                {
                    id = AiVectorCodec.ToStableUuid(record.Id),
                    vector = record.Vector.ToArray(),
                    payload = new
                    {
                        vector_id = record.Id,
                        knowledge_id = record.KnowledgeId,
                        document_id = record.DocumentId,
                        chunk_id = record.ChunkId,
                        index_generation = record.IndexGeneration
                    }
                };
            }).ToArray();
            using var response = await QdrantVectorHttpClient.SendJsonAsync(client, options.Value,
                HttpMethod.Put,
                QdrantVectorHttpClient.PointUri(options.Value, collection, "points?wait=true"),
                new { points }, ct);
            QdrantVectorHttpClient.EnsureSuccess(response, "写入 Qdrant 向量失败");
        }
    }

    public async Task DeleteAsync(string collection, IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        EnsureConfigured();
        AiVectorCodec.ValidateCollection(collection, 1);
        if (ids.Count == 0)
        {
            return;
        }
        var points = ids.Select(AiVectorCodec.ToStableUuid).ToArray();
        using var response = await QdrantVectorHttpClient.SendJsonAsync(
            QdrantVectorHttpClient.CreateClient(outboundHttp), options.Value, HttpMethod.Post,
            QdrantVectorHttpClient.PointUri(options.Value, collection, "points/delete?wait=true"),
            new { points }, ct);
        QdrantVectorHttpClient.EnsureSuccess(response, "删除 Qdrant 向量失败");
    }

    public async Task DeleteByFilterAsync(string collection, AiVectorFilter filter, CancellationToken ct = default)
    {
        EnsureConfigured();
        AiVectorCodec.ValidateCollection(collection, 1);
        if (filter.DocumentIds is not { Count: > 0 }
            || filter.DocumentGenerations is not { Count: > 0 })
        {
            throw new InvalidOperationException("Qdrant 兜底删除必须指定文档与精确代次");
        }
        if (filter.KnowledgeIds.Count == 0)
        {
            return;
        }
        using var response = await QdrantVectorHttpClient.SendJsonAsync(
            QdrantVectorHttpClient.CreateClient(outboundHttp), options.Value, HttpMethod.Post,
            QdrantVectorHttpClient.PointUri(options.Value, collection, "points/delete?wait=true"),
            new { filter = BuildFilter(filter) }, ct);
        QdrantVectorHttpClient.EnsureSuccess(response, "按归属删除 Qdrant 向量失败");
    }

    public async Task<IReadOnlyList<AiVectorMatch>> SearchAsync(string collection, ReadOnlyMemory<float> query,
        int topK, AiVectorFilter filter, CancellationToken ct = default)
    {
        EnsureConfigured();
        AiVectorCodec.ValidateCollection(collection, query.Length);
        AiVectorCodec.Validate(query, query.Length);
        if (filter.KnowledgeIds.Count == 0 || filter.DocumentIds?.Count == 0)
        {
            return [];
        }
        using var response = await QdrantVectorHttpClient.SendJsonAsync(
            QdrantVectorHttpClient.CreateClient(outboundHttp), options.Value, HttpMethod.Post,
            QdrantVectorHttpClient.PointUri(options.Value, collection, "points/search"),
            new
            {
                vector = query.ToArray(),
                filter = BuildFilter(filter),
                limit = Math.Clamp(topK, 1, options.Value.MaxSearchResults),
                with_payload = true
            }, ct);
        QdrantVectorHttpClient.EnsureSuccess(response, "检索 Qdrant 向量失败");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var matches = new List<AiVectorMatch>();
        foreach (var point in document.RootElement.GetProperty("result").EnumerateArray())
        {
            var payload = point.GetProperty("payload");
            var knowledgeId = payload.GetProperty("knowledge_id").GetInt64();
            var documentId = payload.GetProperty("document_id").GetInt64();
            var generation = payload.GetProperty("index_generation").GetInt32();
            if (!filter.KnowledgeIds.Contains(knowledgeId)
                || filter.DocumentIds is not null && !filter.DocumentIds.Contains(documentId)
                || filter.DocumentGenerations is { Count: > 0 }
                && (!filter.DocumentGenerations.TryGetValue(documentId, out var expected) || expected != generation))
            {
                continue;
            }
            matches.Add(new AiVectorMatch(
                payload.GetProperty("vector_id").GetString() ?? throw new InvalidOperationException("Qdrant 向量缺少来源标识"),
                knowledgeId,
                documentId,
                payload.GetProperty("chunk_id").GetInt64(),
                point.GetProperty("score").GetDouble()));
        }
        return matches;
    }

    public async Task<bool> IsHealthyAsync(CancellationToken ct = default)
    {
        EnsureConfigured();
        using var response = await QdrantVectorHttpClient.CreateClient(outboundHttp).SendAsync(
            QdrantVectorHttpClient.CreateRequest(options.Value, HttpMethod.Get,
                new Uri($"{options.Value.QdrantEndpoint.TrimEnd('/')}/readyz", UriKind.Absolute)), ct);
        return response.IsSuccessStatusCode;
    }

    private void EnsureConfigured()
    {
        if (!string.Equals(options.Value.Provider, Provider, StringComparison.OrdinalIgnoreCase)
            || options.Value.GetValidationError() is not null)
        {
            throw new InvalidOperationException("Qdrant 尚未正确装配或与部署配置不一致");
        }
    }

    private static JsonElement BuildFilter(AiVectorFilter filter)
    {
        // Qdrant 的 match.any 必须是纯值数组（如 [10,11]）；写成 [{value:10}] 会被 400 拒绝。
        var must = new List<object>
        {
            new
            {
                key = "knowledge_id",
                match = new { any = filter.KnowledgeIds.ToArray() }
            }
        };
        if (filter.DocumentIds is { Count: > 0 })
        {
            must.Add(new
            {
                key = "document_id",
                match = new { any = filter.DocumentIds.ToArray() }
            });
        }
        if (filter.DocumentGenerations is { Count: > 0 })
        {
            must.Add(new
            {
                should = filter.DocumentGenerations.Select(pair => new
                {
                    must = new object[]
                    {
                        new { key = "document_id", match = new { value = pair.Key } },
                        new { key = "index_generation", match = new { value = pair.Value } }
                    }
                }).ToArray()
            });
        }
        return JsonSerializer.SerializeToElement(new { must }, JsonDefaults.Web);
    }

}
