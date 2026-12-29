using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.SharedKernel.Options;
using System.Net;
using System.Text.Json;

namespace MudAdmin.Modules.AiKnowledge.Persistence.MemoryStores;

/// <summary>Qdrant 记忆向量后端：UUID 点 ID + payload 归属过滤。</summary>
internal sealed class QdrantMemoryStore(
    IOptions<AiVectorStoreOptions> options,
    IOutboundHttpClient outboundHttp) : IAiMemoryVectorStore
{
    public string Provider => AiVectorStoreOptions.Qdrant;

    public async Task EnsureCollectionAsync(int dimension, CancellationToken ct = default)
    {
        var client = QdrantVectorHttpClient.CreateClient(outboundHttp);
        var collection = CollectionName();
        var collectionUri = QdrantVectorHttpClient.CollectionUri(options.Value, collection);
        using var response = await client.SendAsync(
            QdrantVectorHttpClient.CreateRequest(options.Value, HttpMethod.Get, collectionUri), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            using var created = await QdrantVectorHttpClient.SendJsonAsync(client, options.Value,
                HttpMethod.Put, collectionUri, new
                {
                    vectors = new { size = dimension, distance = "Cosine" }
                }, ct);
            QdrantVectorHttpClient.EnsureSuccess(created, "创建记忆向量集合失败");
            return;
        }

        QdrantVectorHttpClient.EnsureSuccess(response, "读取记忆向量集合失败");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var vectors = document.RootElement.GetProperty("result").GetProperty("config")
            .GetProperty("params").GetProperty("vectors");
        var existingDimension = vectors.GetProperty("size").GetInt32();
        if (existingDimension != dimension)
        {
            throw new InvalidOperationException("记忆向量集合维度与当前 Embedding 模型不一致");
        }
    }

    public async Task UpsertAsync(IReadOnlyList<AiMemoryVectorRecord> records, CancellationToken ct = default)
    {
        if (records.Count == 0)
        {
            return;
        }

        var collection = CollectionName();
        var points = records.Select(record => new
        {
            id = AiVectorCodec.ToStableUuid(record.PointId),
            vector = record.Vector.ToArray(),
            payload = new
            {
                point_id = record.PointId,
                memory_id = record.MemoryId,
                user_id = record.UserId,
                agent_id = record.AgentId
            }
        }).ToArray();
        using var response = await QdrantVectorHttpClient.SendJsonAsync(
            QdrantVectorHttpClient.CreateClient(outboundHttp), options.Value, HttpMethod.Put,
            QdrantVectorHttpClient.PointUri(options.Value, collection, "points?wait=true"),
            new { points }, ct);
        QdrantVectorHttpClient.EnsureSuccess(response, "写入记忆向量失败");
    }

    public async Task DeleteAsync(IReadOnlyList<string> pointIds, CancellationToken ct = default)
    {
        if (pointIds.Count == 0)
        {
            return;
        }

        var points = pointIds.Select(AiVectorCodec.ToStableUuid).ToArray();
        using var response = await QdrantVectorHttpClient.SendJsonAsync(
            QdrantVectorHttpClient.CreateClient(outboundHttp), options.Value, HttpMethod.Post,
            QdrantVectorHttpClient.PointUri(options.Value, CollectionName(), "points/delete?wait=true"),
            new { points }, ct);
        QdrantVectorHttpClient.EnsureSuccess(response, "删除记忆向量失败");
    }

    public async Task<IReadOnlyList<AiMemoryVectorMatch>> SearchAsync(ReadOnlyMemory<float> query, int topK,
        AiMemoryVectorFilter filter, CancellationToken ct = default)
    {
        object payload;
        if (filter.AgentId is { } agentId)
        {
            // 全局记忆（agent_id 为空）与本智能体记忆都可见；min_should=1 保证 should 生效。
            payload = new
            {
                must = new object[] { new { key = "user_id", match = new { value = filter.UserId } } },
                should = new object[]
                {
                    new { key = "agent_id", is_null = true },
                    new { key = "agent_id", match = new { value = agentId } }
                },
                min_should = 1
            };
        }
        else
        {
            payload = new
            {
                must = new object[] { new { key = "user_id", match = new { value = filter.UserId } } }
            };
        }

        using var response = await QdrantVectorHttpClient.SendJsonAsync(
            QdrantVectorHttpClient.CreateClient(outboundHttp), options.Value, HttpMethod.Post,
            QdrantVectorHttpClient.PointUri(options.Value, CollectionName(), "points/search"),
            new { vector = query.ToArray(), filter = payload, limit = Math.Clamp(topK, 1, 100), with_payload = true },
            ct);
        QdrantVectorHttpClient.EnsureSuccess(response, "检索记忆向量失败");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var matches = new List<AiMemoryVectorMatch>();
        foreach (var point in document.RootElement.GetProperty("result").EnumerateArray())
        {
            var pointPayload = point.GetProperty("payload");
            matches.Add(new AiMemoryVectorMatch(
                pointPayload.GetProperty("memory_id").GetInt64(),
                point.GetProperty("score").GetDouble()));
        }

        return matches;
    }

    private string CollectionName()
    {
        var prefix = options.Value.CollectionPrefix;
        if (string.IsNullOrWhiteSpace(prefix))
        {
            throw new InvalidOperationException("记忆向量集合前缀未配置");
        }

        return AiMemoryVectorKeys.CollectionName(prefix);
    }
}
