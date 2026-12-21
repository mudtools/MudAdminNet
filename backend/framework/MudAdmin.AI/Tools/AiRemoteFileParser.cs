using System.Net;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 远程文件解析（docs/需求说明-05-AI.md FR-5）：
/// HTTPS + 出站策略（Outbound:AiRemoteFile）+ 公网地址校验与连接层固定 IP + 禁止重定向 + 体积/字符/页数上限，
/// 下载后经 Contracts <see cref="IDocumentTextExtractor"/> 抽取；不落库、不缓存原文。
/// 图片/音频/视频明确拒绝并提示改用附件。
/// <para>
/// 总开关不再单独配置：<c>Outbound:AiRemoteFile:Mode=Disabled</c> 即能力关闭（避免两把开关互相打脸）。
/// </para>
/// </summary>
public sealed partial class AiRemoteFileParser(
    IDocumentTextExtractor textExtractor,
    IOptionsMonitor<AiOptions> options,
    IOptionsMonitor<OutboundPolicyOptions> outbound,
    ILogger<AiRemoteFileParser> logger) : IAiRemoteFileParser
{
    private static readonly JsonSerializerOptions SerializerOptions = JsonDefaults.Web;

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".tiff", ".svg", ".ico",
        ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".flac", ".wma",
        ".mp4", ".avi", ".mov", ".mkv", ".webm"
    };

    public bool Enabled => outbound.CurrentValue.AiRemoteFile.Mode != OutboundMode.Disabled;

    public async Task<AiRemoteFileParseResult> ParseAsync(AiRemoteFileParseRequest request,
        CancellationToken ct = default)
    {
        var settings = options.CurrentValue.RemoteFile;
        var policy = outbound.CurrentValue.AiRemoteFile;
        if (policy.Mode == OutboundMode.Disabled)
        {
            return AiRemoteFileParseResult.Fail("远程文件解析未启用");
        }
        if (!Uri.TryCreate(request.Url?.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return AiRemoteFileParseResult.Fail("仅支持 https 地址的远程文件");
        }
        try
        {
            // 出站策略（Outbound:AiRemoteFile）+ 公网地址校验：与连接器/表单数据源共用同一执行点
            await OutboundPolicyGuard.EnsureAllowedAsync(uri, policy, "远程文件 ", ct);
        }
        catch (DomainException ex)
        {
            return AiRemoteFileParseResult.Fail(ex.Message);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 5, 300)));
        try
        {
            // 连接层固定本次校验通过的 IP（防 DNS 重绑定）：复用统一出站 Handler，禁代理/重定向/Cookie
            using var handler = PublicAddressGuard.CreateHandler("远程文件 ");
            handler.AutomaticDecompression = DecompressionMethods.All;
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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "远程文件解析失败（host={Host}）")]
        public static partial void LogParseFailed(ILogger logger, Exception exception, string host);
    }
}
