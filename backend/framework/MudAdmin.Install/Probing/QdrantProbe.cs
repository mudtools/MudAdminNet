using System.Net.Http;

using Microsoft.Extensions.Logging;

using MudAdmin.Infrastructure.Abstractions.Http;

namespace MudAdmin.Install;

/// <summary>
/// Qdrant 探测：GET {endpoint}/readyz，2xx 即视为就绪。
/// 使用统一出站端口（登记键 mudadmin-install-probe），超时与密钥不落日志。
/// </summary>
public sealed partial class QdrantProbe(IOutboundHttpClient outboundHttp, ILogger<QdrantProbe> logger)
    : IVectorStoreProbe
{
    private const int HttpTimeoutSeconds = 30;

    /// <inheritdoc />
    public string Provider => AiVectorStoreOptions.Qdrant;

    /// <inheritdoc />
    public Task<VectorExtensionInfo?> DetectExtensionAsync(DbSpec database, CancellationToken cancellationToken)
        => Task.FromResult<VectorExtensionInfo?>(null);

    /// <inheritdoc />
    public async Task<VectorStoreProbeResult> ProbeAsync(VectorStoreSpec vectorStore,
        CancellationToken cancellationToken)
    {
        var url = vectorStore.QdrantEndpoint.TrimEnd('/') + "/readyz";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(HttpTimeoutSeconds));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(vectorStore.QdrantApiKey))
            {
                request.Headers.Add("api-key", vectorStore.QdrantApiKey);
            }

            using var client = outboundHttp.CreateClient(OutboundClientKeys.InstallProbe);
            using var response = await client.SendAsync(request, timeout.Token);
            if (response.IsSuccessStatusCode)
            {
                return new VectorStoreProbeResult(true, "Qdrant 服务就绪",
                    $"GET {url} 返回 HTTP {(int)response.StatusCode}", null, vectorStore.Provider, false, null);
            }

            var body = await SafeReadBodyAsync(response, cancellationToken);
            return new VectorStoreProbeResult(false, $"Qdrant 服务未就绪（HTTP {(int)response.StatusCode}）",
                PgVectorProbe.Truncate(body),
                "请确认 Qdrant 已启动、服务地址正确；若使用 API Key，请核对密钥与访问策略。",
                vectorStore.Provider, false, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Log.LogTimeout(logger, url);
            return new VectorStoreProbeResult(false, "连接 Qdrant 超时", null,
                "请检查服务地址、网络与防火墙后重试。", vectorStore.Provider, false, null);
        }
        catch (HttpRequestException ex)
        {
            Log.LogRequestFailed(logger, ex, url);
            return new VectorStoreProbeResult(false, "无法连接 Qdrant 服务", PgVectorProbe.Truncate(ex.Message),
                "请确认服务地址是否为 http/https、端口是否放通，以及 Qdrant 是否已启动。",
                vectorStore.Provider, false, null);
        }
        catch (Exception ex)
        {
            Log.LogUnexpectedFailed(logger, ex, url);
            return new VectorStoreProbeResult(false, "Qdrant 连通性测试失败", PgVectorProbe.Truncate(ex.Message),
                "请检查服务地址与网络后重试；若仍失败，请下载日志并联系技术支持。",
                vectorStore.Provider, false, null);
        }
    }

    private static async Task<string> SafeReadBodyAsync(HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Qdrant 就绪探针超时：{Url}")]
        public static partial void LogTimeout(ILogger logger, string url);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Qdrant 就绪探针请求失败：{Url}")]
        public static partial void LogRequestFailed(ILogger logger, Exception exception, string url);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Qdrant 就绪探针异常：{Url}")]
        public static partial void LogUnexpectedFailed(ILogger logger, Exception exception, string url);
    }
}
