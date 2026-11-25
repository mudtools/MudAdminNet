using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Platform.Integration.RemoteOptions;

/// <summary>
/// 受控远程数据源实现（Workflow:Form:OptionSources）：
/// 仅 https + GET、禁重定向与 Cookie、域名白名单、公网地址校验、响应大小上限、
/// 单次超时 1~10s、ICacheStore 缓存 0~3600s、最多 500 条选项。
/// 只暴露 sourceKey，真实地址不出现在接口与错误文案中。
/// </summary>
public sealed class HttpRemoteOptionSource(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<RemoteOptionSourceOptions> options,
    ICacheStore cache) : IRemoteOptionSource
{
    /// <summary>远程数据源专用命名 HttpClient</summary>
    public const string HttpClientName = "workflow-form-options";

    /// <summary>单次响应最大字节数</summary>
    public const int MaxResponseBytes = 64 * 1024;

    /// <summary>单次最多返回选项条数</summary>
    public const int MaxOptions = 500;

    /// <summary>单次请求允许的查询参数总数（含数据源地址已有参数）</summary>
    public const int MaxParameters = 32;

    /// <summary>规范化后查询串最大字符数（不含前导问号）</summary>
    public const int MaxQueryLength = 8192;

    /// <summary>单个查询参数名最大字符数（解码后）</summary>
    public const int MaxParameterNameLength = 256;

    /// <summary>单个查询参数值最大字符数（解码后）</summary>
    public const int MaxParameterValueLength = 2048;

    /// <summary>后台登记的数据源地址最大字符数（去除首尾空白前）</summary>
    public const int MaxConfiguredUrlLength = 16 * 1024;

    public IReadOnlyCollection<RemoteOptionSourceInfo> Sources
        => options.CurrentValue.OptionSources.Keys
            .Select(key => new RemoteOptionSourceInfo(key))
            .ToArray();

    public bool IsRegistered(string sourceKey)
        => !string.IsNullOrWhiteSpace(sourceKey) && Find(sourceKey) is not null;

    public async Task<IReadOnlyList<RemoteOptionItem>> FetchAsync(string sourceKey,
        IReadOnlyDictionary<string, string>? parameters = null, CancellationToken ct = default)
    {
        var entry = Find(sourceKey)
                    ?? throw new DomainException($"表单数据源[{sourceKey}]未登记");
        var key = entry.Key;
        var config = entry.Config;

        if (config.Url is null
            || config.Url.Length > MaxConfiguredUrlLength
            || string.IsNullOrWhiteSpace(config.Url)
            || !Uri.TryCreate(config.Url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new DomainException($"表单数据源[{key}]地址必须是合法的 https 地址");
        }
        var requestUri = AppendParameters(uri, parameters, key);
        EnsureWhitelisted(key, requestUri.Host);
        await PublicAddressGuard.EnsurePublicAsync(requestUri, "表单数据源 ", ct);

        var cacheSeconds = Math.Clamp(config.CacheSeconds, 0, 3600);
        var cacheKey = BuildCacheKey(key, requestUri);
        if (cacheSeconds > 0 && await cache.GetAsync<List<RemoteOptionItem>>(cacheKey, ct) is { } cached)
        {
            return cached;
        }

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(config.TimeoutMs, 1000, 10_000)));

        HttpResponseMessage response;
        try
        {
            response = await client.GetAsync(requestUri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DomainException($"表单数据源[{key}]请求超时");
        }
        catch (HttpRequestException)
        {
            throw new DomainException($"表单数据源[{key}]网络错误");
        }

        using (response)
        {
            if ((int)response.StatusCode is >= 300 and <= 399)
            {
                // 连接层必须禁用自动重定向；实现层拒绝最终返回到这里的 3xx，不读取其响应体。
                throw new DomainException($"表单数据源[{key}]禁止重定向");
            }
            if (!response.IsSuccessStatusCode)
            {
                throw new DomainException($"表单数据源[{key}]返回 HTTP {(int)response.StatusCode}");
            }

            string text;
            try
            {
                text = await ReadLimitedAsync(response, key, timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new DomainException($"表单数据源[{key}]读取响应超时");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                throw new DomainException($"表单数据源[{key}]网络错误");
            }
            var items = ParseOptions(text, key);
            if (items.Count > MaxOptions)
            {
                throw new DomainException($"表单数据源[{key}]返回选项超过 {MaxOptions} 条上限");
            }
            if (cacheSeconds > 0)
            {
                await cache.SetAsync(cacheKey, items, TimeSpan.FromSeconds(cacheSeconds), ct);
            }
            return items;
        }
    }

    private (string Key, RemoteOptionSourceConfig Config)? Find(string sourceKey)
    {
        foreach (var (key, config) in options.CurrentValue.OptionSources)
        {
            if (string.Equals(key, sourceKey, StringComparison.OrdinalIgnoreCase))
            {
                return (key, config);
            }
        }
        return null;
    }

    private void EnsureWhitelisted(string sourceKey, string host)
    {
        var allowed = options.CurrentValue.AllowedHosts;
        if (allowed is { Length: > 0 } && !allowed.Any(pattern => HostMatches(host, pattern)))
        {
            throw new DomainException($"表单数据源[{sourceKey}]域名不在白名单内");
        }
    }

    private static bool HostMatches(string host, string pattern)
    {
        var rule = pattern.Trim();
        if (rule.StartsWith("*.", StringComparison.Ordinal))
        {
            return host.EndsWith(rule[1..], StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(host, rule, StringComparison.OrdinalIgnoreCase);
    }

    private static Uri AppendParameters(Uri uri, IReadOnlyDictionary<string, string>? parameters, string sourceKey)
    {
        if (parameters is { Count: > MaxParameters })
        {
            throw new DomainException($"表单数据源[{sourceKey}]查询参数超过 {MaxParameters} 个上限");
        }

        var rawQuery = uri.Query.TrimStart('?');
        if (rawQuery.Length > MaxQueryLength)
        {
            throw new DomainException($"表单数据源[{sourceKey}]查询串超过 {MaxQueryLength} 字符上限");
        }

        var pairs = new List<(string Name, string Value)>();
        foreach (var segment in rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = segment.IndexOf('=');
            var rawName = separator < 0 ? segment : segment[..separator];
            var rawValue = separator < 0 ? string.Empty : segment[(separator + 1)..];
            var pair = (Name: DecodeQueryPart(rawName).Trim(), Value: DecodeQueryPart(rawValue));
            if (pair.Name.Length == 0 || pair.Value.Length == 0)
            {
                continue;
            }
            EnsureNameLength(pair.Name, sourceKey);
            EnsureValueLength(pair.Value, sourceKey);
            pairs.Add(pair);
        }

        if (parameters is not null)
        {
            foreach (var (name, value) in parameters)
            {
                var normalizedName = name.Trim();
                if (normalizedName.Length == 0 || string.IsNullOrEmpty(value))
                {
                    continue;
                }
                EnsureNameLength(normalizedName, sourceKey);
                EnsureValueLength(value, sourceKey);
                pairs.Add((normalizedName, value));
            }
        }

        if (pairs.Count > MaxParameters)
        {
            throw new DomainException($"表单数据源[{sourceKey}]查询参数超过 {MaxParameters} 个上限");
        }

        var query = string.Join('&', pairs
            .OrderBy(pair => pair.Name, StringComparer.Ordinal)
            .ThenBy(pair => pair.Value, StringComparer.Ordinal)
            .Select(pair => $"{Uri.EscapeDataString(pair.Name)}={Uri.EscapeDataString(pair.Value)}"));
        if (query.Length > MaxQueryLength)
        {
            throw new DomainException($"表单数据源[{sourceKey}]查询串超过 {MaxQueryLength} 字符上限");
        }

        var builder = new UriBuilder(uri)
        {
            Query = query,
            // HTTP 不发送片段；缓存键与出网请求均忽略它，避免等价请求产生多份缓存。
            Fragment = string.Empty
        };
        return builder.Uri;
    }

    private static string DecodeQueryPart(string value)
        => Uri.UnescapeDataString(value.Replace("+", " ", StringComparison.Ordinal));

    private static void EnsureNameLength(string value, string sourceKey)
    {
        if (value.Length > MaxParameterNameLength)
        {
            throw new DomainException($"表单数据源[{sourceKey}]单个查询参数名超过 {MaxParameterNameLength} 字符上限");
        }
    }

    private static void EnsureValueLength(string value, string sourceKey)
    {
        if (value.Length > MaxParameterValueLength)
        {
            throw new DomainException($"表单数据源[{sourceKey}]单个查询参数值超过 {MaxParameterValueLength} 字符上限");
        }
    }

    private static string BuildCacheKey(string sourceKey, Uri requestUri)
        => $"workflow:form:options:{sourceKey}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(requestUri.AbsoluteUri)))}";

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, string sourceKey,
        CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[8192];
        using var memory = new MemoryStream();
        var truncated = false;
        while (memory.Length < MaxResponseBytes)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read <= 0)
            {
                break;
            }
            var take = (int)Math.Min(read, MaxResponseBytes - memory.Length);
            memory.Write(buffer, 0, take);
            if (take < read)
            {
                truncated = true;
                break;
            }
        }

        if (!truncated && memory.Length == MaxResponseBytes && await stream.ReadAsync(buffer, ct) > 0)
        {
            truncated = true;
        }
        if (truncated)
        {
            throw new DomainException($"表单数据源[{sourceKey}]响应超过 {MaxResponseBytes / 1024}KB 上限");
        }
        return Encoding.UTF8.GetString(memory.ToArray());
    }

    private static List<RemoteOptionItem> ParseOptions(string text, string sourceKey)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new DomainException($"表单数据源[{sourceKey}]返回内容不是合法 JSON");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new DomainException($"表单数据源[{sourceKey}]返回内容必须是选项数组");
            }
            var items = new List<RemoteOptionItem>(document.RootElement.GetArrayLength());
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    throw new DomainException($"表单数据源[{sourceKey}]的选项必须是对象");
                }
                var value = ReadScalar(element, "value");
                if (value is null)
                {
                    throw new DomainException($"表单数据源[{sourceKey}]的选项缺少 value");
                }
                var label = ReadScalar(element, "label") ?? value;
                items.Add(new RemoteOptionItem(label, value));
            }
            return items;
        }
    }

    private static string? ReadScalar(JsonElement element, string name)
    {
        JsonElement property;
        foreach (var item in element.EnumerateObject())
        {
            if (!string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            property = item.Value;
            return property.ValueKind switch
            {
                JsonValueKind.String => property.GetString(),
                JsonValueKind.Number => property.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null
            };
        }
        return null;
    }
}
