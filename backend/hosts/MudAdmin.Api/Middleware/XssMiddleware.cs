using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// XSS 过滤中间件（对应源 XssFilter + XssHttpServletRequestWrapper，docs §3.4 第 7 级）：
/// 在模型绑定之前清洗 query string / 表单字段 / JSON 请求体中的字符串值。
/// 语义是「剥离危险标签与伪协议」，不做 HTML 转义——转义引号会破坏 JSON 报文结构，
/// 与源端 EscapeUtil.clean（HTMLFilter）一致。上传、SSE、显式标注 [SkipXss] 的端点跳过。
/// 超过 <c>Xss:MaxBodyBytes</c> 的请求体不参与清洗，但会按路径每小时采样告警一次，
/// 避免"以为在防护、其实全跳过"。
/// </summary>
public sealed partial class XssMiddleware(RequestDelegate next, ILogger<XssMiddleware> logger)
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        // 保留中文原文，不转义为 \uXXXX（业务报文可读性 + 与源端一致）
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>按路径记录上次"跳过清洗"告警时间（Unix 毫秒），用于小时级采样节流</summary>
    private readonly ConcurrentDictionary<string, long> _lastSkipWarning = new(StringComparer.Ordinal);

    public async Task InvokeAsync(HttpContext context, IOptionsMonitor<XssOptions> optionsMonitor, TimeProvider timeProvider)
    {
        var options = optionsMonitor.CurrentValue;
        if (!options.Enabled || ShouldSkip(context, options))
        {
            await next(context);
            return;
        }

        try
        {
            if (options.SanitizeQuery && context.Request.Query.Count > 0)
            {
                SanitizeQuery(context);
            }

            if (options.SanitizeForm && context.Request.HasFormContentType
                && !context.Request.ContentType!.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
            {
                await SanitizeFormAsync(context);
            }
            else if (options.SanitizeJsonBody && IsJsonRequest(context.Request))
            {
                await SanitizeJsonBodyAsync(context, options, timeProvider);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 清洗失败不阻断业务（源端过滤器异常同样只记录），但保留请求原貌
            Log.LogWarning1(logger, ex, context.Request.Path);
        }

        await next(context);
    }

    private static bool ShouldSkip(HttpContext context, XssOptions options)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<SkipXssAttribute>() is not null)
        {
            return true;
        }

        var path = context.Request.Path;
        return options.ExcludePaths.Any(prefix =>
            path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsJsonRequest(HttpRequest request)
    {
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsDelete(request.Method))
        {
            return false;
        }

        var contentType = request.ContentType;
        if (string.IsNullOrEmpty(contentType))
        {
            return false;
        }

        return contentType.Contains("json", StringComparison.OrdinalIgnoreCase);
    }

    private static void SanitizeQuery(HttpContext context)
    {
        var sanitized = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var (key, value) in context.Request.Query)
        {
            var values = value.Select(v => HtmlSanitizer.Clean(v)).ToArray();
            changed |= !values.SequenceEqual(value.Select(v => v ?? string.Empty));
            sanitized[key] = new StringValues(values);
        }

        if (changed)
        {
            context.Request.Query = new QueryCollection(sanitized);
        }
    }

    private static async Task SanitizeFormAsync(HttpContext context)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (form.Count == 0)
        {
            return;
        }

        var changed = false;
        var sanitized = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in form)
        {
            var values = value.Select(v =>
            {
                var clean = HtmlSanitizer.Clean(v);
                changed |= !string.Equals(clean, v, StringComparison.Ordinal);
                return clean;
            }).ToArray();
            sanitized[key] = new StringValues(values);
        }

        if (changed)
        {
            context.Request.Form = new FormCollection(sanitized, form.Files);
        }
    }

    private async Task SanitizeJsonBodyAsync(HttpContext context, XssOptions options, TimeProvider timeProvider)
    {
        if (options.MaxBodyBytes <= 0
            || context.Request.ContentLength is { } declaredLength && declaredLength > options.MaxBodyBytes)
        {
            WarnSkippedOnce(context, options, timeProvider, context.Request.ContentLength);
            return;
        }

        context.Request.EnableBuffering(options.MaxBodyBytes);

        // 不依赖 Content-Length：分块传输（长度未知）同样有界读取，避免绕过 XSS 清洗
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        var exceeded = false;
        while (true)
        {
            var toRead = (int)Math.Min(chunk.Length, options.MaxBodyBytes + 1L - buffer.Length);
            if (toRead <= 0)
            {
                exceeded = true;
                break;
            }

            var read = await context.Request.Body.ReadAsync(chunk.AsMemory(0, toRead), context.RequestAborted);
            if (read == 0)
            {
                break;
            }

            buffer.Write(chunk, 0, read);
            if (buffer.Length > options.MaxBodyBytes)
            {
                exceeded = true;
                break;
            }
        }

        context.Request.Body.Position = 0;
        if (exceeded)
        {
            // 超过 MaxBodyBytes：跳过改写，交由请求体大小限制处理；必须留痕，避免"以为在防护"
            WarnSkippedOnce(context, options, timeProvider, context.Request.ContentLength);
            return;
        }

        var raw = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(raw);
        }
        catch (JsonException)
        {
            // 非合法 JSON（例如客户端 Content-Type 误标）：原样放行，交由模型绑定报错
            return;
        }

        if (root is null || !SanitizeNode(root))
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(root.ToJsonString(WriteOptions));
        context.Request.Body = new MemoryStream(bytes);
        context.Request.ContentLength = bytes.Length;
    }

    /// <summary>同一路径每小时最多打一条"跳过清洗"告警（并发下仅一个线程输出）</summary>
    private void WarnSkippedOnce(HttpContext context, XssOptions options, TimeProvider timeProvider, long? declaredLength)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var last = _lastSkipWarning.GetOrAdd(path, 0L);
        if (now - last < TimeSpan.FromHours(1).TotalMilliseconds)
        {
            return;
        }

        if (!_lastSkipWarning.TryUpdate(path, now, last))
        {
            return;
        }

        Log.LogWarning2(logger, path, options.MaxBodyBytes, declaredLength?.ToString(CultureInfo.InvariantCulture) ?? "未知");
    }

    /// <summary>递归清洗 JSON 字符串值（对象键不动，避免破坏载荷契约）</summary>
    private static bool SanitizeNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                {
                    var changed = false;
                    foreach (var key in obj.Select(pair => pair.Key).ToList())
                    {
                        var child = obj[key];
                        if (child is null)
                        {
                            continue;
                        }

                        if (child is JsonValue value && value.TryGetValue<string>(out var text))
                        {
                            var clean = HtmlSanitizer.Clean(text);
                            if (!string.Equals(clean, text, StringComparison.Ordinal))
                            {
                                obj[key] = JsonValue.Create(clean);
                                changed = true;
                            }
                        }
                        else
                        {
                            changed |= SanitizeNode(child);
                        }
                    }
                    return changed;
                }

            case JsonArray array:
                {
                    var changed = false;
                    for (var i = 0; i < array.Count; i++)
                    {
                        var child = array[i];
                        if (child is null)
                        {
                            continue;
                        }

                        if (child is JsonValue value && value.TryGetValue<string>(out var text))
                        {
                            var clean = HtmlSanitizer.Clean(text);
                            if (!string.Equals(clean, text, StringComparison.Ordinal))
                            {
                                array[i] = JsonValue.Create(clean);
                                changed = true;
                            }
                        }
                        else
                        {
                            changed |= SanitizeNode(child);
                        }
                    }
                    return changed;
                }

            default:
                return false;
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "XSS 清洗失败，已跳过：{Path}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, Microsoft.AspNetCore.Http.PathString path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "XSS 清洗已跳过：{Path} 请求体超过 Xss:MaxBodyBytes={Limit}（声明长度 {Declared}），该请求不参与清洗")]
        public static partial void LogWarning2(ILogger logger, string path, int limit, string declared);

    }
}
