using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// XSS 过滤中间件（对应源 XssFilter + XssHttpServletRequestWrapper，docs/需求说明-01-系统基础设施.md 第 7 级）：
/// 在模型绑定之前清洗 query string / 表单字段 / JSON 请求体中的字符串值。
/// 语义是「剥离危险标签与伪协议」，不做 HTML 转义——转义引号会破坏 JSON 报文结构，
/// 与源端 EscapeUtil.clean（HTMLFilter）一致。上传、SSE、显式标注 [SkipXss] 的端点跳过。
/// 超过 <c>Xss:MaxBodyBytes</c> 的请求体不参与清洗，但会按路径每小时采样告警一次，
/// 避免"以为在防护、其实全跳过"。
/// </summary>
public sealed partial class XssMiddleware(RequestDelegate next, ILogger<XssMiddleware> logger)
{
    private static readonly JsonWriterOptions WriteOptions = new()
    {
        // 保留中文原文，不转义为 \uXXXX（业务报文可读性 + 与源端一致）
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly SearchValues<byte> DangerCandidates = SearchValues.Create("jJvVdD\\"u8);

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
        var maxBytes = options.MaxBodyBytes + 1L;
        var capacity = context.Request.ContentLength is > 0
            ? (int)Math.Min(context.Request.ContentLength.Value, maxBytes)
            : (int)Math.Min(16 * 1024, maxBytes);
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(256, capacity));
        try
        {
            var total = 0;
            while (true)
            {
                var toRead = (int)Math.Min(buffer.Length - total, maxBytes - total);
                if (toRead <= 0)
                {
                    WarnSkippedOnce(context, options, timeProvider, context.Request.ContentLength);
                    return;
                }

                var read = await context.Request.Body.ReadAsync(buffer.AsMemory(total, toRead), context.RequestAborted);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total == buffer.Length && total < maxBytes)
                {
                    var grown = ArrayPool<byte>.Shared.Rent((int)Math.Min(maxBytes, Math.Max(8192, total * 2L)));
                    buffer.AsSpan(0, total).CopyTo(grown);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = grown;
                }
            }

            if (total > options.MaxBodyBytes)
            {
                WarnSkippedOnce(context, options, timeProvider, context.Request.ContentLength);
                return;
            }

            var json = buffer.AsSpan(0, total);
            if (json.IsEmpty || !MayContainDirtyJson(json))
            {
                return;
            }

            byte[]? sanitized;
            try
            {
                sanitized = SanitizeJson(json);
            }
            catch (JsonException)
            {
                // 非合法 JSON（例如客户端 Content-Type 误标）：原样放行，交由模型绑定报错
                return;
            }

            if (sanitized is null)
            {
                return;
            }

            context.Request.Body = new MemoryStream(sanitized, writable: false);
            context.Request.ContentLength = sanitized.Length;
        }
        finally
        {
            if (context.Request.Body.CanSeek)
            {
                context.Request.Body.Position = 0;
            }

            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static bool MayContainDirtyJson(ReadOnlySpan<byte> json)
    {
        if (json.IndexOf((byte)'<') >= 0)
        {
            return true;
        }

        var remaining = json;
        while (true)
        {
            var index = remaining.IndexOfAny(DangerCandidates);
            if (index < 0)
            {
                return false;
            }

            var candidate = remaining[index];
            var current = remaining[index..];
            remaining = remaining[(index + 1)..];
            if (candidate == (byte)'\\')
            {
                if (remaining.Length > 0 && remaining[0] is (byte)'b' or (byte)'f')
                {
                    return true;
                }

                if (remaining.Length >= 5 && remaining[0] == (byte)'u'
                    && TryParseHexQuad(remaining.Slice(1, 4), out var value) && value <= 0x7F)
                {
                    return true;
                }

                continue;
            }

            var lower = candidate | 0x20;
            if ((lower == (byte)'j' && StartsWithIgnoreCase(current, "javascript"u8))
                || (lower == (byte)'v' && StartsWithIgnoreCase(current, "vbscript"u8))
                || (lower == (byte)'d' && StartsWithIgnoreCase(current, "data"u8)))
            {
                return true;
            }
        }
    }

    private static bool StartsWithIgnoreCase(ReadOnlySpan<byte> value, ReadOnlySpan<byte> prefix)
    {
        if (value.Length < prefix.Length)
        {
            return false;
        }

        for (var index = 0; index < prefix.Length; index++)
        {
            if ((value[index] | 0x20) != prefix[index])
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseHexQuad(ReadOnlySpan<byte> value, out int result)
    {
        result = 0;
        foreach (var digit in value)
        {
            result <<= 4;
            if (digit is >= (byte)'0' and <= (byte)'9')
            {
                result += digit - (byte)'0';
            }
            else if (digit is >= (byte)'a' and <= (byte)'f')
            {
                result += digit - (byte)'a' + 10;
            }
            else if (digit is >= (byte)'A' and <= (byte)'F')
            {
                result += digit - (byte)'A' + 10;
            }
            else
            {
                return false;
            }
        }

        return true;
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

    private static byte[]? SanitizeJson(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        using var output = new MemoryStream(json.Length);
        using var writer = new Utf8JsonWriter(output, WriteOptions);
        var changed = false;

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    writer.WriteStartObject();
                    break;
                case JsonTokenType.EndObject:
                    writer.WriteEndObject();
                    break;
                case JsonTokenType.StartArray:
                    writer.WriteStartArray();
                    break;
                case JsonTokenType.EndArray:
                    writer.WriteEndArray();
                    break;
                case JsonTokenType.PropertyName:
                    writer.WritePropertyName(reader.GetString()!);
                    break;
                case JsonTokenType.String:
                    var text = reader.GetString()!;
                    var clean = HtmlSanitizer.Clean(text);
                    changed |= !string.Equals(clean, text, StringComparison.Ordinal);
                    writer.WriteStringValue(clean);
                    break;
                case JsonTokenType.Number:
                    writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                    break;
                case JsonTokenType.True:
                    writer.WriteBooleanValue(true);
                    break;
                case JsonTokenType.False:
                    writer.WriteBooleanValue(false);
                    break;
                case JsonTokenType.Null:
                    writer.WriteNullValue();
                    break;
                default:
                    throw new JsonException("不支持的 JSON 令牌");
            }
        }

        writer.Flush();
        return changed ? output.ToArray() : null;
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
