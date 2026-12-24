using System.Globalization;
using System.Net;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.AI.Information;

/// <summary>
/// Web 搜索/抓取端口（FR-D.1）的 HTTP 实现：把 <c>Ai:WebSearch:Endpoint</c> 当作通用搜索引擎端点，
/// 约定返回 JSON（对象 <c>{ "hits": [...] }</c> 或直接数组），元素字段 title/name、url/link、snippet/content 均可识别。
/// <para>
/// 出站双重闸门：<see cref="AiWebSearchOptions.Enabled"/> 与 <c>Outbound:AiWebSearch:Mode</c> 取 AND；
/// 目标主机在每次调用时经 <see cref="OutboundPolicyGuard"/>（策略 + 公网校验）后才发请求。
/// </para>
/// </summary>
internal sealed partial class HttpAiWebSearchProvider(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<AiWebSearchOptions> options,
    IOptionsMonitor<OutboundPolicyOptions> outbound,
    ILogger<HttpAiWebSearchProvider> logger) : IAiWebSearchProvider
{
    public const string HttpClientName = "mudadmin-ai-websearch";

    /// <summary>单次抓取正文的字符上限（超出截断并标注，避免上下文爆炸）。</summary>
    internal const int MaxFetchChars = 8_000;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<AiWebSearchResponse> SearchAsync(string query, int topN, CancellationToken ct = default)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            return new AiWebSearchResponse([], "Web 搜索未启用（Ai:WebSearch:Enabled=false）");
        }

        if (!TryResolveEndpoint(settings, out var endpoint))
        {
            return new AiWebSearchResponse([], "Web 搜索未配置端点（Ai:WebSearch:Endpoint 为空）");
        }

        try
        {
            await OutboundPolicyGuard.EnsureAllowedAsync(endpoint, outbound.CurrentValue.AiWebSearch,
                "Web 搜索", ct).ConfigureAwait(false);
        }
        catch (DomainException ex)
        {
            return new AiWebSearchResponse([], ex.Message);
        }

        var separator = endpoint.Query.Length > 0 ? "&" : "?";
        var requestUrl = string.Concat(endpoint.GetLeftPart(UriPartial.Path), endpoint.Query, separator,
            "query=", Uri.EscapeDataString(query),
            "&topN=", Math.Clamp(topN, 1, settings.MaxResults).ToString(CultureInfo.InvariantCulture));

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 1, 120)));
            using var response = await httpClientFactory.CreateClient(HttpClientName)
                .GetAsync(requestUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new AiWebSearchResponse([]);
            }

            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);

            return new AiWebSearchResponse(ParseHits(document), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogWebSearchFailed(logger, ex);
            return new AiWebSearchResponse([], "Web 搜索调用失败，请稍后重试或改用其他检索方式");
        }
    }

    public async Task<AiWebSearchResponse> FetchAsync(string url, CancellationToken ct = default)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            return new AiWebSearchResponse([], "Web 抓取未启用（Ai:WebSearch:Enabled=false）");
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var target)
            || target.Scheme is not ("http" or "https"))
        {
            return new AiWebSearchResponse([], "抓取地址必须是绝对 http/https URL");
        }

        try
        {
            await OutboundPolicyGuard.EnsureAllowedAsync(target, outbound.CurrentValue.AiWebSearch,
                "Web 抓取", ct).ConfigureAwait(false);
        }
        catch (DomainException ex)
        {
            return new AiWebSearchResponse([], ex.Message);
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 1, 120)));
            using var response = await httpClientFactory.CreateClient(HttpClientName)
                .GetAsync(target, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var reader = new StreamReader(stream);
            var builder = new System.Text.StringBuilder();
            var buffer = new char[4096];
            while (builder.Length < MaxFetchChars && await reader.ReadAsync(buffer, timeout.Token).ConfigureAwait(false) > 0)
            {
                builder.Append(buffer);
            }

            var truncated = builder.Length > MaxFetchChars;
            var snippet = (truncated ? builder.ToString(0, MaxFetchChars) : builder.ToString()).Trim();
            var title = $"{target.Host}{target.AbsolutePath}";
            return new AiWebSearchResponse([new AiWebSearchHit(title, target.ToString(), snippet)], null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogWebFetchFailed(logger, ex, target);
            return new AiWebSearchResponse([], "网页抓取失败，请稍后重试或换一个链接");
        }
    }

    private static bool TryResolveEndpoint(AiWebSearchOptions settings, out Uri endpoint)
    {
        endpoint = null!;
        if (string.IsNullOrWhiteSpace(settings.Endpoint)
            || !Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var parsed)
            || parsed.Scheme is not ("http" or "https"))
        {
            return false;
        }

        endpoint = parsed;
        return true;
    }

    /// <summary>兼容对象包数组与裸数组两种上游形状；缺字段留空而不是抛错。</summary>
    private static IReadOnlyList<AiWebSearchHit> ParseHits(JsonDocument document)
    {
        var root = document.RootElement;
        var array = root.ValueKind == JsonValueKind.Array
            ? root
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("hits", out var hits)
                && hits.ValueKind == JsonValueKind.Array
                ? hits
                : default;

        if (array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<AiWebSearchHit>();
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var title = ReadString(element, "title", "name") ?? string.Empty;
            var url = ReadString(element, "url", "link") ?? string.Empty;
            var snippet = ReadString(element, "snippet", "content", "description") ?? string.Empty;
            if (title.Length == 0 && url.Length == 0 && snippet.Length == 0)
            {
                continue;
            }

            items.Add(new AiWebSearchHit(title, url, snippet));
        }

        return items;
    }

    private static string? ReadString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value)
                && value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            {
                return value.ToString().Trim();
            }
        }

        return null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Web 搜索调用失败，已回错误信封（上游端点不可用或响应非法）")]
        public static partial void LogWebSearchFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "网页抓取失败，已回错误信封（{Url}）")]
        public static partial void LogWebFetchFailed(ILogger logger, Exception exception, Uri url);
    }
}
