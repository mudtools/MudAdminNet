using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Net;
using System.Text.Json;
using System.Text;

namespace MudAdmin.Modules.AiKnowledge.Tests.VectorStores;

public sealed class AiVectorProviderTests
{
    private static readonly float[] QueryVector = [1f, 0f];
    private static readonly float[] UnitVector = [1f];

    [Fact]
    public async Task Qdrant写入应使用稳定UUID并保留精确代次()
    {
        var handler = new RecordingHandler("""{"result":{"status":"completed"}}""");
        var store = CreateQdrant(handler);
        var record = new AiVectorRecord("500:900", 1, 2, 900, 3, new float[] { 0.25f, -0.5f });

        await store.UpsertAsync("mudadmin_ai_knowledge_1", [record]);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("/collections/mudadmin_ai_knowledge_1/points?wait=true", request.Uri);
        Assert.Equal("test-key", request.Authorization);
        using var body = JsonDocument.Parse(request.Body);
        var point = body.RootElement.GetProperty("points")[0];
        Assert.Equal("500:900", point.GetProperty("payload").GetProperty("vector_id").GetString());
        Assert.Equal(3, point.GetProperty("payload").GetProperty("index_generation").GetInt32());
        Assert.Equal(record.Vector.ToArray(), point.GetProperty("vector").EnumerateArray().Select(a => a.GetSingle()));
        Assert.Equal(point.GetProperty("id").GetString(),
            AiVectorRrfTests.ToUuid("500:900").ToString());
    }

    [Fact]
    public async Task Qdrant检索应携带文档代次过滤并还原来源标识()
    {
        var handler = new RecordingHandler("""
        {"result":[{"id":"00000000-0000-0000-0000-000000000001","score":0.75,
        "payload":{"vector_id":"500:900","knowledge_id":1,"document_id":2,"chunk_id":900,"index_generation":3}}]}
        """);
        var store = CreateQdrant(handler);

        var matches = await store.SearchAsync("collection", QueryVector, 5,
            new AiVectorFilter([1], [2], new Dictionary<long, int> { [2] = 3 }));

        var request = Assert.Single(handler.Requests);
        using var body = JsonDocument.Parse(request.Body);
        var must = body.RootElement.GetProperty("filter").GetProperty("must");
        Assert.Equal(3, must.GetArrayLength());
        Assert.Equal("knowledge_id", must[0].GetProperty("key").GetString());
        Assert.Equal(1, must[0].GetProperty("match").GetProperty("any")[0].GetInt64());
        Assert.Equal("document_id", must[1].GetProperty("key").GetString());
        Assert.Equal(2, must[1].GetProperty("match").GetProperty("any")[0].GetInt64());
        var generationScope = Assert.Single(must[2].GetProperty("should").EnumerateArray());
        Assert.Equal("document_id", generationScope.GetProperty("must")[0].GetProperty("key").GetString());
        Assert.Equal(2, generationScope.GetProperty("must")[0].GetProperty("match").GetProperty("value").GetInt64());
        Assert.Equal("index_generation", generationScope.GetProperty("must")[1].GetProperty("key").GetString());
        Assert.Equal(3, generationScope.GetProperty("must")[1].GetProperty("match").GetProperty("value").GetInt32());
        Assert.Equal(5, body.RootElement.GetProperty("limit").GetInt32());
        var match = Assert.Single(matches);
        Assert.Equal("500:900", match.Id);
        Assert.Equal(900, match.ChunkId);
        Assert.Equal(0.75, match.Score);
    }

    [Fact]
    public async Task Qdrant精确删除与兜底删除应保留不同请求语义()
    {
        var handler = new RecordingHandler("""{"result":{"status":"completed"}}""");
        var store = CreateQdrant(handler);

        await store.DeleteAsync("collection", ["500:900"]);
        await store.DeleteByFilterAsync("collection",
            new AiVectorFilter([1], [2], new Dictionary<long, int> { [2] = 3 }));

        Assert.Equal(2, handler.Requests.Count);
        using var exact = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal(AiVectorRrfTests.ToUuid("500:900").ToString(),
            exact.RootElement.GetProperty("points")[0].GetGuid().ToString());
        using var filtered = JsonDocument.Parse(handler.Requests[1].Body);
        var must = filtered.RootElement.GetProperty("filter").GetProperty("must");
        Assert.Equal(3, must.GetArrayLength());
        Assert.Equal(1, must[0].GetProperty("match").GetProperty("any")[0].GetInt64());
        Assert.Equal(2, must[1].GetProperty("match").GetProperty("any")[0].GetInt64());
        var generationScope = Assert.Single(must[2].GetProperty("should").EnumerateArray());
        Assert.Equal(2, generationScope.GetProperty("must")[0].GetProperty("match").GetProperty("value").GetInt64());
        Assert.Equal(3, generationScope.GetProperty("must")[1].GetProperty("match").GetProperty("value").GetInt32());
    }

    [Fact]
    public async Task Qdrant多文档代次应使用独立或条件()
    {
        var handler = new RecordingHandler("""{"result":[]}""");
        var store = CreateQdrant(handler);

        await store.SearchAsync("collection", QueryVector, 5,
            new AiVectorFilter([1], [2, 4], new Dictionary<long, int> { [2] = 3, [4] = 5 }));

        var request = Assert.Single(handler.Requests);
        using var body = JsonDocument.Parse(request.Body);
        var must = body.RootElement.GetProperty("filter").GetProperty("must");
        Assert.Equal(3, must.GetArrayLength());
        Assert.Equal(2, must[1].GetProperty("match").GetProperty("any").GetArrayLength());
        var scopes = must[2].GetProperty("should").EnumerateArray().ToArray();
        Assert.Equal(2, scopes.Length);
        Assert.Equal(2, scopes[0].GetProperty("must")[0].GetProperty("match").GetProperty("value").GetInt64());
        Assert.Equal(3, scopes[0].GetProperty("must")[1].GetProperty("match").GetProperty("value").GetInt32());
        Assert.Equal(4, scopes[1].GetProperty("must")[0].GetProperty("match").GetProperty("value").GetInt64());
        Assert.Equal(5, scopes[1].GetProperty("must")[1].GetProperty("match").GetProperty("value").GetInt32());
    }

    [Fact]
    public async Task Qdrant兜底删除缺少文档或代次应在出网前拒绝()
    {
        var handler = new RecordingHandler("{}");
        var store = CreateQdrant(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.DeleteByFilterAsync("collection", new AiVectorFilter([1])));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.DeleteByFilterAsync("collection", new AiVectorFilter([1], [2])));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Qdrant已存在集合维度不一致应明确失败()
    {
        var handler = new RecordingHandler("""
        {"result":{"config":{"params":{"vectors":{"size":4,"distance":"Cosine"}}}}}
        """);
        var store = CreateQdrant(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.EnsureCollectionAsync(new AiVectorCollectionSpec("collection", 3, "Cosine")));

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Qdrant集合标识注入应在出网前被拒绝()
    {
        var handler = new RecordingHandler("{}");
        var store = CreateQdrant(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.UpsertAsync("collection;drop", [new AiVectorRecord("1:2", 1, 2, 2, 1, UnitVector.AsMemory())]));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void 固定RRF应融合名次并归一化引用分数()
    {
        var first = new[]
        {
            new AiVectorMatch("1:10", 1, 1, 10, 0.9),
            new AiVectorMatch("1:20", 1, 1, 20, 0.8)
        };
        var second = new[]
        {
            new AiVectorMatch("2:20", 2, 2, 20, 0.95),
            new AiVectorMatch("2:30", 2, 2, 30, 0.7)
        };

        var fused = AiVectorRrf.Fuse([first, second], 3);

        Assert.Equal([20L, 10L, 30L], fused.Select(a => a.ChunkId));
        Assert.Equal(1d, fused[0].Score);
        Assert.InRange(fused[1].Score, 0d, 1d);
        Assert.True(fused[1].Score > fused[2].Score);
    }

    [Fact]
    public void 融合代表匹配应取名次更好的通道而非原始分数更高的通道()
    {
        // 同一块在两路都命中：关键词路名次更好（1），向量路原始分数更高（0.99）。
        // RRF 只认名次，代表匹配必须保留关键词路，来源标记不能被向量路抹掉。
        var keyword = new[] { new AiVectorMatch("keyword:20", 1, 1, 20, 0.4, "keyword_keyword") };
        var vector = new[]
        {
            new AiVectorMatch("1:10", 1, 1, 10, 0.99),
            new AiVectorMatch("1:20", 1, 1, 20, 0.98)
        };

        var fused = AiVectorRrf.Fuse([keyword, vector], 5);

        var hit = Assert.Single(fused, match => match.ChunkId == 20);
        Assert.Equal("keyword_keyword", hit.Source);
        Assert.Equal("keyword:20", hit.Id);
    }

    private static QdrantVectorStore CreateQdrant(RecordingHandler handler)
    {
        var outbound = Substitute.For<IOutboundHttpClient>();
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:6333/")
        };
        outbound.CreateClient(OutboundClientKeys.Qdrant).Returns(client);
        return new QdrantVectorStore(Options.Create(new AiVectorStoreOptions
        {
            Provider = AiVectorStoreOptions.Qdrant,
            QdrantEndpoint = "http://127.0.0.1:6333",
            QdrantApiKey = "test-key"
        }), outbound);
    }

    private sealed class RecordingHandler(string responseBody) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Uri, string? Authorization, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri?.PathAndQuery ?? "",
                request.Headers.TryGetValues("api-key", out var apiKeys)
                    ? string.Join(",", apiKeys)
                    : null,
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            };
        }
    }
}

public static class AiVectorRrfTests
{
    public static Guid ToUuid(string value)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes);
    }
}
