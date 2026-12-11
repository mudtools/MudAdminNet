using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 远程文件解析（docs/PRD/AI能力完善方案.md FR-5）：
/// HTTPS + 域名白名单 + DNS 解析结果内网地址拦截 + 禁止重定向 + 体积/字符/页数上限，
/// 下载后经 Contracts <see cref="IDocumentTextExtractor"/> 抽取；不落库、不缓存原文。
/// 图片/音频/视频明确拒绝并提示改用附件。
/// </summary>
public sealed partial class AiRemoteFileParser(
    IDocumentTextExtractor textExtractor,
    IOptionsMonitor<AiOptions> options,
    ILogger<AiRemoteFileParser> logger) : IAiRemoteFileParser
{
    private static readonly JsonSerializerOptions SerializerOptions = JsonDefaults.Web;

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".tiff", ".svg", ".ico",
        ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".flac", ".wma",
        ".mp4", ".avi", ".mov", ".mkv", ".webm"
    };

    public bool Enabled => options.CurrentValue.RemoteFile.Enabled;

    public async Task<AiRemoteFileParseResult> ParseAsync(AiRemoteFileParseRequest request,
        CancellationToken ct = default)
    {
        var settings = options.CurrentValue.RemoteFile;
        if (!settings.Enabled)
        {
            return AiRemoteFileParseResult.Fail("远程文件解析未启用");
        }
        if (!Uri.TryCreate(request.Url?.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return AiRemoteFileParseResult.Fail("仅支持 https 地址的远程文件");
        }

        var whitelist = settings.AllowedDomains
            .Where(domain => !string.IsNullOrWhiteSpace(domain))
            .Select(domain => domain.Trim().TrimStart('.'))
            .ToArray();
        if (whitelist.Length == 0 || !whitelist.Any(domain =>
                string.Equals(uri.Host, domain, StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)))
        {
            return AiRemoteFileParseResult.Fail("该域名不在远程解析白名单中");
        }
        if (await ResolvesToBlockedAddressAsync(uri.Host, ct))
        {
            return AiRemoteFileParseResult.Fail("远程地址解析到内网/回环地址，已拒绝访问");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 5, 300)));
        try
        {
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.All
            };
            using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            using var httpRequest = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await client.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            var status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                return AiRemoteFileParseResult.Fail("远程文件发生重定向，请直接提供最终地址");
            }
            if (!response.IsSuccessStatusCode)
            {
                return AiRemoteFileParseResult.Fail($"远程文件下载失败（HTTP {status}）");
            }

            var maxBytes = Math.Clamp(settings.MaxBytes, 1024, 100 * 1024 * 1024);
            if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
            {
                return AiRemoteFileParseResult.Fail($"文件超过 {maxBytes / (1024 * 1024)} MB 上限");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                {
                    return AiRemoteFileParseResult.Fail($"文件超过 {maxBytes / (1024 * 1024)} MB 上限");
                }
                buffer.Write(chunk, 0, read);
            }

            var fileName = ResolveFileName(request.FileName, uri, response);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return AiRemoteFileParseResult.Fail("无法识别远程文件名，请提供 fileName 或使用带扩展名的地址");
            }

            var extension = Path.GetExtension(fileName);
            if (MediaExtensions.Contains(extension))
            {
                return AiRemoteFileParseResult.Fail("该文件类型暂不支持远程解析，请上传附件");
            }
            if (!textExtractor.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                return AiRemoteFileParseResult.Fail("该文件类型暂不支持远程解析，请上传附件");
            }

            var result = await textExtractor.ExtractAsync(buffer.ToArray(), fileName,
                DocumentExtractionLimitsFactory.ApplyRagSwitches(
                    new DocumentExtractionLimits(Math.Clamp(settings.MaxChars, 1000, 500_000),
                        Math.Clamp(settings.MaxPages, 1, 500),
                        MaxOcrPages: settings.PdfOcrMaxPages,
                        OcrBudgetSeconds: settings.PdfOcrBudgetSeconds),
                    options.CurrentValue.Rag), timeout.Token);
            if (!result.Success)
            {
                return AiRemoteFileParseResult.Fail(string.IsNullOrWhiteSpace(result.Error)
                    ? "远程文件解析失败，请稍后重试"
                    : result.Error);
            }

            return AiRemoteFileParseResult.Ok(result.Text, fileName, result.Truncated);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return AiRemoteFileParseResult.Fail("远程文件解析超时，请稍后重试");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogParseFailed(logger, ex, uri.Host);
            return AiRemoteFileParseResult.Fail("远程文件解析失败，请稍后重试");
        }
    }

    public async Task<string> ParseJsonAsync(string url, string? fileName, CancellationToken ct = default)
    {
        var result = await ParseAsync(new AiRemoteFileParseRequest(url, fileName), ct);
        return result.Success
            ? JsonSerializer.Serialize(new { result.FileName, result.Text, result.Truncated }, SerializerOptions)
            : JsonSerializer.Serialize(new { error = result.Error }, SerializerOptions);
    }

    private static string? ResolveFileName(string? requested, Uri uri, HttpResponseMessage response)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            return requested.Trim();
        }

        var fromHeader = response.Content.Headers.ContentDisposition?.FileNameStar
                         ?? response.Content.Headers.ContentDisposition?.FileName;
        if (!string.IsNullOrWhiteSpace(fromHeader))
        {
            return fromHeader.Trim().Trim('"');
        }

        var fromPath = Path.GetFileName(uri.AbsolutePath);
        return string.IsNullOrWhiteSpace(fromPath) ? null : Uri.UnescapeDataString(fromPath);
    }

    /// <summary>域名解析结果中只要出现内网/回环/链路本地地址就拒绝（防 SSRF）。</summary>
    private static async Task<bool> ResolvesToBlockedAddressAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal))
        {
            return IsBlocked(literal);
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct);
            return addresses.Length == 0 || addresses.Any(IsBlocked);
        }
        catch (SocketException)
        {
            // 解析失败交给下载阶段报错，这里不误判为内网
            return false;
        }
    }

    private static bool IsBlocked(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal
                   || (address.GetAddressBytes()[0] & 0xFE) == 0xFC;
        }

        var bytes = address.GetAddressBytes();
        return bytes[0] == 0
               || bytes[0] == 10
               || bytes[0] == 127
               || (bytes[0] == 169 && bytes[1] == 254)
               || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
               || (bytes[0] == 192 && bytes[1] == 168)
               || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "远程文件解析失败（host={Host}）")]
        public static partial void LogParseFailed(ILogger logger, Exception exception, string host);
    }
}
