using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Documents.Parsing.External;

/// <summary>
/// 外部文档解析器（MinerU / Docling）HTTP 适配：
/// URL 与令牌来自 <c>Ai:Rag:ExternalParser:*</c>（部署注入），出站过 <see cref="OutboundPolicyGuard"/>（内网友好，不做公网地址校验）。
/// <para>
/// 调用失败/超时/响应无法识别一律返回 <c>Success=false</c> 的中文原因，由索引准备阶段回落本地引擎；
/// 仅用户取消上抛 <see cref="OperationCanceledException"/>。仅 Web 宿主与 AiWorker 装配，其他执行端按未装配降级。
/// <para>每次实际发起调用都会经 <paramref name="onUsage"/> 发出成本归因事件（组合根转发到 <c>sys_ai_usage</c>）。</para>
/// </summary>
public sealed partial class ExternalDocumentParser(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<AiOptions> options,
    IOptionsMonitor<OutboundPolicyOptions> outbound,
    ILogger<ExternalDocumentParser> logger,
    ExternalDocumentParseUsageHandler? onUsage = null) : IExternalDocumentParser
{
    /// <summary>命名客户端名：注册侧固定禁代理/禁重定向/禁 Cookie。</summary>
    public const string HttpClientName = "mudadmin-external-parser";

    private const int MinTimeoutSeconds = 5;
    private const int MaxTimeoutSeconds = 600;

    public bool IsConfigured(string profile) => TryResolveEndpoint(profile, out _);

    public async Task<DocumentTextResult> ParseAsync(ExternalDocumentParseRequest request,
        CancellationToken ct = default)
    {
        if (!TryResolveEndpoint(request.Profile, out var endpoint))
        {
            return DocumentTextResult.Fail($"未配置或未知的外部解析档位：{request.Profile}");
        }
        try
        {
            // 解析器多为内网部署，只做模式与白名单判定（公网校验会误伤私网地址）
            OutboundPolicyGuard.EnsureHostAllowed(endpoint.Target, outbound.CurrentValue.AiParser, "外部文档解析 ");
        }
        catch (DomainException ex)
        {
            return DocumentTextResult.Fail(ex.Message);
        }

        var rag = options.CurrentValue.Rag;
        var maxBytes = Math.Max(rag.MaxDocumentBytes, 1024);
        if (request.Length > maxBytes)
        {
            return DocumentTextResult.Fail($"文档超过 {maxBytes / (1024 * 1024)} MB 外部解析上限");
        }
        if (request.Content is not { CanRead: true })
        {
            return DocumentTextResult.Fail("文档流不可读，无法调用外部解析器");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(rag.ExternalParser.TimeoutSeconds,
            MinTimeoutSeconds, MaxTimeoutSeconds)));
        var startedAt = Stopwatch.GetTimestamp();
        var success = false;
        try
        {
            try
            {
                using var client = httpClientFactory.CreateClient(HttpClientName);
                // 超时统一由 CancellationTokenSource 表达，避免客户端默认 100s 抢先取消
                client.Timeout = Timeout.InfiniteTimeSpan;
                using var form = BuildMultipart(request, endpoint.FieldName);
                using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint.Target) { Content = form };
                // 令牌只由部署注入（Ai__Rag__ExternalParser__ApiKey）；缺失时按无鉴权调用，失败再回落本地。
                if (!string.IsNullOrWhiteSpace(rag.ExternalParser.ApiKey))
                {
                    httpRequest.Headers.Authorization = new("Bearer", rag.ExternalParser.ApiKey);
                }
                using var response = await client.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token);

                var status = (int)response.StatusCode;
                if (status is >= 300 and < 400) return DocumentTextResult.Fail("外部解析器发生重定向，请改用最终服务地址");
                if (!response.IsSuccessStatusCode) return DocumentTextResult.Fail($"外部解析器返回 HTTP {status}");

                var (body, error) = await ReadBodyAsync(response, maxBytes, timeout.Token);
                if (error is not null)
                {
                    return DocumentTextResult.Fail(error);
                }
                var mapped = ExternalDocumentResponseMapper.Map(body!, endpoint.Kind, rag.MaxDocumentChars);
                success = mapped.Success;
                return mapped;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return DocumentTextResult.Fail("外部解析器调用超时，已按本地引擎回落");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.CallFailed(logger, endpoint.Target.Host, ex);
                return DocumentTextResult.Fail("外部解析器调用失败，已按本地引擎回落");
            }
        }
        finally
        {
            // 成本归因尽力而为：上报失败不得影响主结果；调用方取消不落失败行
            if (onUsage is not null && !ct.IsCancellationRequested)
            {
                try
                {
                    await onUsage(new ExternalDocumentParseUsage(request.UserId, request.Profile, startedAt, success),
                        CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Log.UsageReportFailed(logger, ex);
                }
            }
        }
    }

    private bool TryResolveEndpoint(string profile, out ExternalParserEndpoint endpoint)
    {
        endpoint = null!;
        var external = options.CurrentValue.Rag.ExternalParser;
        string? rawUrl;
        string field;
        ExternalParserKind kind;
        switch (AiKnowledgeParseProfile.Normalize(profile))
        {
            case AiKnowledgeParseProfile.MinerU:
                rawUrl = external.MinerUUrl;
                field = "file";
                kind = ExternalParserKind.MinerU;
                break;
            case AiKnowledgeParseProfile.Docling:
                rawUrl = external.DoclingUrl;
                field = "files";
                kind = ExternalParserKind.Docling;
                break;
            default:
                return false;
        }

        if (string.IsNullOrWhiteSpace(rawUrl)
            || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
               && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var builder = new UriBuilder(uri)
        {
            Path = $"{uri.AbsolutePath.TrimEnd('/')}/{ResolvePathSegment(kind)}",
            Query = string.Empty,
            Fragment = string.Empty
        };
        endpoint = new ExternalParserEndpoint(builder.Uri, field, kind);
        return true;
    }

    private static string ResolvePathSegment(ExternalParserKind kind) => kind switch
    {
        ExternalParserKind.MinerU => "api/v1/extract",
        ExternalParserKind.Docling => "v1/convert",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static MultipartFormDataContent BuildMultipart(ExternalDocumentParseRequest request, string fieldName)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new StreamContent(request.Content);
        if (MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType))
        {
            fileContent.Headers.ContentType = mediaType;
        }
        form.Add(fileContent, fieldName, SanitizeFileName(request.FileName));
        return form;
    }

    /// <summary>multipart 文件名只保留基础名并剔除引号与换行，避免头部注入。</summary>
    private static string SanitizeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName)?.Replace("\"", string.Empty)
            .Replace("\r", string.Empty)
            .Replace("\n", string.Empty);
        return string.IsNullOrWhiteSpace(name) ? "document" : name;
    }

    private static async Task<(string? Body, string? Error)> ReadBodyAsync(HttpResponseMessage response,
        int maxBytes, CancellationToken ct)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                {
                    return (null, $"外部解析器响应超过 {maxBytes / (1024 * 1024)} MB 体积上限");
                }
                buffer.Write(chunk, 0, read);
            }
            return (Encoding.UTF8.GetString(buffer.ToArray()), null);
        }
        catch (IOException ex)
        {
            return (null, $"外部解析器响应读取失败：{ex.Message}");
        }
    }

    private sealed record ExternalParserEndpoint(Uri Target, string FieldName, ExternalParserKind Kind);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "外部文档解析调用失败（host={Host}）")]
        public static partial void CallFailed(ILogger logger, string host, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "外部文档解析成本归因上报失败")]
        public static partial void UsageReportFailed(ILogger logger, Exception exception);
    }
}
