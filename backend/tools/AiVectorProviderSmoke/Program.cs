using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;

var provider = Environment.GetEnvironmentVariable("MUDADMIN_VECTOR_SMOKE_PROVIDER") ?? "";
if (!string.Equals(provider, AiVectorStoreOptions.PgVector, StringComparison.OrdinalIgnoreCase)
    && !string.Equals(provider, AiVectorStoreOptions.Qdrant, StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("请显式设置 MUDADMIN_VECTOR_SMOKE_PROVIDER=PgVector 或 Qdrant；本工具不参与默认门禁。");
    return 2;
}

var connectionString = Environment.GetEnvironmentVariable("MUDADMIN_VECTOR_SMOKE_PG_CONNECTION") ?? "";
var endpoint = Environment.GetEnvironmentVariable("MUDADMIN_VECTOR_SMOKE_QDRANT_ENDPOINT") ?? "";
var apiKey = Environment.GetEnvironmentVariable("MUDADMIN_VECTOR_SMOKE_QDRANT_API_KEY") ?? "";
var options = Options.Create(new AiVectorStoreOptions
{
    Provider = provider,
    CollectionPrefix = "mudadmin_smoke",
    PgVectorConnectionString = connectionString,
    QdrantEndpoint = endpoint,
    QdrantApiKey = apiKey
});
var validationError = options.Value.GetValidationError();
if (validationError is not null)
{
    Console.Error.WriteLine(validationError);
    return 2;
}

var collection = $"mudadmin_smoke_{Guid.NewGuid():N}";
var factory = new HttpClientFactory();
IVectorStore store = string.Equals(provider, AiVectorStoreOptions.PgVector, StringComparison.OrdinalIgnoreCase)
    ? new PgVectorVectorStore(options, Options.Create(new AiRagOptions()))
    : new QdrantVectorStore(options, factory);
using var httpClient = factory.Client;
const long knowledgeId = 990001;
const long documentId = 990002;
var records = new[]
{
    new AiVectorRecord("500:900", knowledgeId, documentId, 900, 1, new float[] { 1f, 0f, 0f }),
    new AiVectorRecord("501:901", knowledgeId, documentId, 901, 2, new float[] { 0f, 1f, 0f })
};
try
{
    if (!await store.IsHealthyAsync())
    {
        throw new InvalidOperationException("Provider 健康检查失败");
    }
    await store.EnsureCollectionAsync(new AiVectorCollectionSpec(collection, 3, "Cosine"));
    await store.UpsertAsync(collection, records);
    var generationOne = await store.SearchAsync(collection, new float[] { 1f, 0f, 0f }, 10,
        new AiVectorFilter([knowledgeId], [documentId], new Dictionary<long, int> { [documentId] = 1 }));
    if (generationOne.Count != 1 || generationOne[0].ChunkId != 900)
    {
        throw new InvalidOperationException("精确代次检索失败");
    }
    await store.DeleteAsync(collection, [records[1].Id]);
    var remaining = await store.SearchAsync(collection, new float[] { 0f, 1f, 0f }, 10,
        new AiVectorFilter([knowledgeId], [documentId], new Dictionary<long, int> { [documentId] = 2 }));
    if (remaining.Count != 0)
    {
        throw new InvalidOperationException("精确向量 ID 删除失败");
    }
    await store.UpsertAsync(collection, [records[1]]);
    await store.DeleteByFilterAsync(collection,
        new AiVectorFilter([knowledgeId], [documentId], new Dictionary<long, int> { [documentId] = 2 }));
    await store.DeleteByFilterAsync(collection,
        new AiVectorFilter([knowledgeId], [documentId], new Dictionary<long, int> { [documentId] = 2 }));
    var afterCleanup = await store.SearchAsync(collection, new float[] { 0f, 1f, 0f }, 10,
        new AiVectorFilter([knowledgeId], [documentId], new Dictionary<long, int> { [documentId] = 2 }));
    if (afterCleanup.Count != 0)
    {
        throw new InvalidOperationException("代次兜底删除或幂等复扫失败");
    }
    Console.WriteLine($"{provider} 真机冒烟通过：健康、Ensure、Upsert、精确代次 Search、Delete、DeleteByFilter 与幂等复扫。");
    return 0;
}
finally
{
    try
    {
        foreach (var generation in records.Select(a => a.IndexGeneration).Distinct())
        {
            await store.DeleteByFilterAsync(collection, new AiVectorFilter([knowledgeId], [documentId],
                new Dictionary<long, int> { [documentId] = generation }));
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"清理冒烟集合失败：{ex.Message}");
    }
}

internal sealed class HttpClientFactory : IHttpClientFactory
{
    public HttpClient Client { get; } = Create();

    public HttpClient CreateClient(string name)
    {
        if (name != QdrantVectorStore.HttpClientName)
        {
            throw new InvalidOperationException("未知 HttpClient 名称");
        }
        var endpoint = Environment.GetEnvironmentVariable("MUDADMIN_VECTOR_SMOKE_QDRANT_ENDPOINT");
        Client.BaseAddress = new Uri(endpoint!.TrimEnd('/') + "/");
        Client.Timeout = TimeSpan.FromSeconds(30);
        return Client;
    }

    private static HttpClient Create() => new();
}
