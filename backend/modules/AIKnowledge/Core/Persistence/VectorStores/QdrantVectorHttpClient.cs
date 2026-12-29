using System.Net.Http.Json;

using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;

/// <summary>
/// Qdrant HTTP 客户端装配：知识库向量（<see cref="QdrantVectorStore"/>）与记忆向量
/// （<c>QdrantMemoryStore</c>）共用，避免两处各自维护集合 URI、api-key 头与错误响应包装。
/// 出站统一经登记端口（mudadmin-ai-qdrant），地址按部署配置拼绝对 URI。
/// </summary>
internal static class QdrantVectorHttpClient
{
    public static Uri CollectionUri(AiVectorStoreOptions options, string collection)
        => new($"{options.QdrantEndpoint.TrimEnd('/')}/collections/{Uri.EscapeDataString(collection)}",
            UriKind.Absolute);

    public static Uri PointUri(AiVectorStoreOptions options, string collection, string path)
        => new($"{options.QdrantEndpoint.TrimEnd('/')}/collections/{Uri.EscapeDataString(collection)}/{path}",
            UriKind.Absolute);

    public static HttpClient CreateClient(IOutboundHttpClient outboundHttp)
        => outboundHttp.CreateClient(OutboundClientKeys.Qdrant);

    /// <summary>创建带 api-key 头的请求（密钥不落日志）。</summary>
    public static HttpRequestMessage CreateRequest(AiVectorStoreOptions options, HttpMethod method, Uri uri)
    {
        var request = new HttpRequestMessage(method, uri);
        if (!string.IsNullOrWhiteSpace(options.QdrantApiKey))
        {
            // Qdrant 使用 api-key 请求头（非 Authorization: api-key）。
            request.Headers.TryAddWithoutValidation("api-key", options.QdrantApiKey);
        }
        return request;
    }

    public static Task<HttpResponseMessage> SendJsonAsync(HttpClient client, AiVectorStoreOptions options,
        HttpMethod method, Uri uri, object body, CancellationToken ct)
    {
        var request = CreateRequest(options, method, uri);
        request.Content = JsonContent.Create(body);
        return client.SendAsync(request, ct);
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
