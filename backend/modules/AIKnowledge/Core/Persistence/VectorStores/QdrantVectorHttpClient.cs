using System.Net.Http.Headers;

using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// Qdrant HTTP 客户端装配：知识库向量（<see cref="QdrantVectorStore"/>）与记忆向量
/// （<c>QdrantMemoryStore</c>）共用，避免两处各自维护集合 URI、api-key 头与错误响应包装。
/// </summary>
internal static class QdrantVectorHttpClient
{
    public const string HttpClientName = "AiQdrant";

    public static Uri CollectionUri(string collection)
        => new($"collections/{Uri.EscapeDataString(collection)}", UriKind.Relative);

    public static HttpClient CreateClient(IHttpClientFactory httpClientFactory, AiVectorStoreOptions options)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        if (string.IsNullOrWhiteSpace(options.QdrantApiKey))
        {
            return client;
        }

        // Qdrant 使用 api-key 请求头（非 Authorization: api-key）。
        client.DefaultRequestHeaders.TryAddWithoutValidation("api-key", options.QdrantApiKey);
        return client;
    }

    public static void EnsureSuccess(HttpResponseMessage response, string message)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{message}（HTTP {(int)response.StatusCode}）",
                inner: null, response.StatusCode);
        }
    }
}
