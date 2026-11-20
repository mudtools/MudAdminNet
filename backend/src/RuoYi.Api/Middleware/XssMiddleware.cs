using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

using RuoYi.SharedKernel.Options;
using RuoYi.SharedKernel.Security;

namespace RuoYi.Api.Middleware;

/// <summary>
/// XSS 过滤中间件（对应源 XssFilter + XssHttpServletRequestWrapper，docs §3.4 第 7 级）：
/// 在模型绑定之前清洗 query string / 表单字段 / JSON 请求体中的字符串值。
/// 语义是「剥离危险标签与伪协议」，不做 HTML 转义——转义引号会破坏 JSON 报文结构，
/// 与源端 EscapeUtil.clean（HTMLFilter）一致。上传、SSE、显式标注 [SkipXss] 的端点跳过。
/// </summary>
public sealed class XssMiddleware(RequestDelegate next, ILogger<XssMiddleware> logger)
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        // 保留中文原文，不转义为 \uXXXX（业务报文可读性 + 与源端一致）
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public async Task InvokeAsync(HttpContext context, IOptionsMonitor<XssOptions> optionsMonitor)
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
                await SanitizeJsonBodyAsync(context, options);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 清洗失败不阻断业务（源端过滤器异常同样只记录），但保留请求原貌
            logger.LogWarning(ex, "XSS 清洗失败，已跳过：{Path}", context.Request.Path);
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

    private static async Task SanitizeJsonBodyAsync(HttpContext context, XssOptions options)
    {
        if (options.MaxBodyBytes <= 0
            || context.Request.ContentLength is { } declaredLength && declaredLength > options.MaxBodyBytes)
        {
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
            // 超过 MaxBodyBytes：跳过改写，交由请求体大小限制处理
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
}
