using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;
using System.Net.Http;

namespace MudAdmin.Modules.AiKnowledge.Tests.VectorStores;

/// <summary>
/// Qdrant 实连集成测试（默认跳过）：设置
/// <c>MUDADMIN_QDRANT_ENDPOINT</c>（如 http://192.168.90.79:6333）与可选 <c>MUDADMIN_QDRANT_APIKEY</c>
/// 后运行，验证 QdrantVectorStore 的建集合 / 写入 / 过滤检索 / 按归属删除在真实实例上可用。
/// 未配置时以 Skip 显式跳过并计入报告。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Qdrant")]
public sealed class QdrantLiveTests
{
    // CA1861：重复调用的方法参数使用 static readonly 字段
    private static readonly float[] QueryVector = [1f, 0f, 0f, 0f];
    private static readonly float[] DocVector = [0f, 1f, 0f, 0f];

    [SkippableFact]
    public async Task Qdrant向量库应完成建集合写入检索与按归属删除往返()
    {
        var endpoint = Environment.GetEnvironmentVariable("MUDADMIN_QDRANT_ENDPOINT");
        Skip.If(string.IsNullOrWhiteSpace(endpoint), "未配置 MUDADMIN_QDRANT_ENDPOINT，跳过 Qdrant 实连验证");
        var apiKey = Environment.GetEnvironmentVariable("MUDADMIN_QDRANT_APIKEY") ?? string.Empty;
        var store = new QdrantVectorStore(
            Options.Create(new AiVectorStoreOptions
            {
                Provider = AiVectorStoreOptions.Qdrant,
                QdrantEndpoint = endpoint,
                QdrantApiKey = apiKey
            }),
            new StubOutboundHttp(endpoint));

        var name = "mudadmin_it_" + Guid.NewGuid().ToString("N")[..10];
        try
        {
            await store.EnsureCollectionAsync(new AiVectorCollectionSpec(name, 4));

            var records = new[]
            {
                new AiVectorRecord("1:100", 10, 20, 100, 1, QueryVector.AsMemory()),
                new AiVectorRecord("1:101", 11, 21, 101, 1, DocVector.AsMemory())
            };
            await store.UpsertAsync(name, records);

            var matches = await store.SearchAsync(name, QueryVector.AsMemory(), 5,
                new AiVectorFilter([10]));
            var single = Assert.Single(matches);
            Assert.Equal(100, single.ChunkId);
            Assert.Equal("1:100", single.Id);

            Assert.True(await store.IsHealthyAsync());

            // 按归属删除（knowledge=10, document=20, generation=1），删除后该知识库应检索为空。
            await store.DeleteByFilterAsync(name, new AiVectorFilter([10], [20],
                new Dictionary<long, int> { [20] = 1 }));
            var afterDelete = await store.SearchAsync(name, QueryVector.AsMemory(), 5,
                new AiVectorFilter([10]));
            Assert.Empty(afterDelete);
        }
        finally
        {
            await DeleteCollectionAsync(endpoint, apiKey, name);
        }
    }

    private static async Task DeleteCollectionAsync(string endpoint, string apiKey, string name)
    {
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(endpoint.TrimEnd('/') + "/") };
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                client.DefaultRequestHeaders.TryAddWithoutValidation("api-key", apiKey);
            }
            using var response = await client.DeleteAsync($"collections/{Uri.EscapeDataString(name)}");
            _ = response;
        }
        catch
        {
            // 清理失败忽略，避免掩盖测试断言结果。
        }
    }

    private sealed class StubOutboundHttp(string baseUrl) : IOutboundHttpClient
    {
        public HttpClient CreateClient(string clientKey)
            => new() { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/") };
    }
}
