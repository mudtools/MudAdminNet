using System.Buffers;
using System.Text;

using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

using MudAdmin.Api.OperLog;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Api.Middleware;

/// <summary>敏感词请求侧：查询串还原；写请求体先守卫后还原。返回 true 表示已拒绝并写完响应。</summary>
public sealed partial class SensitiveTermRequestRewriter(ILogger<SensitiveTermRequestRewriter> logger)
{
    private const int MaxRequestBytes = 256 * 1024;
    private const string GuardRejectedMessage = "请求包含受保护的敏感内容，已拒绝";
    private const string RequestTooLargeMessage = "请求体超过敏感词处理上限，已拒绝";

    private static readonly HashSet<string> SensitiveFormKeys =
        new(SensitiveFieldMasker.DefaultFields, StringComparer.OrdinalIgnoreCase);

    internal async Task<bool> RewriteAsync(HttpContext context, TermAliasMatcher restoreMatcher,
        TermAliasMatcher guardMatcher, CancellationToken ct)
    {
        RewriteQuery(context.Request, restoreMatcher);

        if (!IsWriteMethod(context.Request.Method) || context.Request.ContentLength == 0)
        {
            return false;
        }

        if (context.Request.HasFormContentType)
        {
            return await RewriteFormAsync(context, restoreMatcher, guardMatcher, ct);
        }

        if (!IsJsonContentType(context.Request.ContentType))
        {
            return false;
        }

        var (body, tooLarge) = await ReadBodyAsync(context.Request, ct);
        if (tooLarge)
        {
            Log.RequestTooLarge(logger, MaxRequestBytes, context.Request.Path.Value ?? string.Empty);
            await RejectAsync(context, RequestTooLargeMessage, ct);
            return true;
        }
        if (body.IsEmpty)
        {
            return false;
        }

        var restored = SensitiveTermJsonRewriter.TryRestoreJson(body.Span, restoreMatcher, guardMatcher,
            out var rewritten, out var guardHit);
        if (guardHit)
        {
            Log.WriteGuardRejectedJson(logger, context.Request.Path.Value ?? string.Empty,
                CurrentUserAmbient.Current?.UserId);
            await RejectAsync(context, GuardRejectedMessage, ct);
            return true;
        }

        if (restored && rewritten is not null)
        {
            await ReplaceBodyAsync(context.Request, rewritten);
        }
        return false;
    }

    private async Task<bool> RewriteFormAsync(HttpContext context, TermAliasMatcher restoreMatcher,
        TermAliasMatcher guardMatcher, CancellationToken ct)
    {
        if (context.Request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true)
        {
            return false;
        }

        var (body, tooLarge) = await ReadBodyAsync(context.Request, ct);
        if (tooLarge)
        {
            Log.RequestTooLarge(logger, MaxRequestBytes, context.Request.Path.Value ?? string.Empty);
            await RejectAsync(context, RequestTooLargeMessage, ct);
            return true;
        }
        if (body.IsEmpty)
        {
            return false;
        }

        var form = new FormCollection(QueryHelpers.ParseQuery(Encoding.UTF8.GetString(body.Span)));
        var values = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        var changed = false;

        foreach (var (key, value) in form)
        {
            if (SensitiveFormKeys.Contains(key))
            {
                values[key] = value;
                continue;
            }

            var items = value.ToArray();
            for (var index = 0; index < items.Length; index++)
            {
                var text = items[index];
                if (text is null)
                {
                    continue;
                }
                if (!guardMatcher.IsEmpty && guardMatcher.Contains(text))
                {
                    Log.WriteGuardRejectedForm(logger, context.Request.Path.Value ?? string.Empty);
                    await RejectAsync(context, GuardRejectedMessage, ct);
                    return true;
                }

                var replaced = restoreMatcher.Replace(text);
                if (!string.Equals(text, replaced, StringComparison.Ordinal))
                {
                    items[index] = replaced;
                    changed = true;
                }
            }
            values[key] = items;
        }

        context.Request.Form = changed ? new FormCollection(values, form.Files) : form;
        return false;
    }

    private static void RewriteQuery(HttpRequest request, TermAliasMatcher matcher)
    {
        if (request.Query.Count == 0)
        {
            return;
        }

        var changed = false;
        var values = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in request.Query)
        {
            if (SensitiveFormKeys.Contains(key))
            {
                values[key] = value;
                continue;
            }

            var items = value.ToArray();
            for (var index = 0; index < items.Length; index++)
            {
                var text = items[index];
                if (text is null)
                {
                    continue;
                }
                var replaced = matcher.Replace(text);
                if (!string.Equals(text, replaced, StringComparison.Ordinal))
                {
                    items[index] = replaced;
                    changed = true;
                }
            }
            values[key] = items;
        }

        if (changed)
        {
            request.Query = new QueryCollection(values);
        }
    }

    private static async Task<(ReadOnlyMemory<byte> Body, bool TooLarge)> ReadBodyAsync(HttpRequest request,
        CancellationToken ct)
    {
        if (request.ContentLength is > MaxRequestBytes)
        {
            return (ReadOnlyMemory<byte>.Empty, true);
        }

        request.EnableBuffering(MaxRequestBytes);
        var initialCapacity = request.ContentLength is > 0 and <= MaxRequestBytes
            ? (int)request.ContentLength.Value
            : 8192;
        var buffer = new ArrayBufferWriter<byte>(initialCapacity);
        var chunk = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (true)
            {
                var read = await request.Body.ReadAsync(chunk.AsMemory(), ct);
                if (read == 0)
                {
                    break;
                }
                if (buffer.WrittenCount + read > MaxRequestBytes)
                {
                    request.Body.Position = 0;
                    return (ReadOnlyMemory<byte>.Empty, true);
                }
                buffer.Write(chunk.AsSpan(0, read));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        request.Body.Position = 0;
        return (buffer.WrittenMemory, false);
    }

    private static async Task ReplaceBodyAsync(HttpRequest request, byte[] body)
    {
        var previous = request.Body;
        request.Body = new MemoryStream(body, writable: false);
        request.ContentLength = body.Length;
        await previous.DisposeAsync();
    }

    private static async Task RejectAsync(HttpContext context, string message, CancellationToken ct)
    {
        context.Items[Middleware.SensitiveTermMiddleware.RequestRejectedItemKey] = true;
        OperLogOutcome.MarkFailure(context, message);
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(R.Fail(HttpStatus.BadRequest, message), ct);
    }

    private static bool IsWriteMethod(string method)
        => HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method);

    private static bool IsJsonContentType(string? contentType)
        => MediaTypeHeaderValue.TryParse(contentType, out var mediaType)
           && (mediaType.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
               || mediaType.MediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "敏感词写守卫拒绝请求：{Path}（用户 {UserId}）")]
        public static partial void WriteGuardRejectedJson(ILogger logger, string path, long? userId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "敏感词写守卫拒绝表单请求：{Path}")]
        public static partial void WriteGuardRejectedForm(ILogger logger, string path);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "敏感词处理拒绝：请求体超过 {Limit} 字节（{Path}）")]
        public static partial void RequestTooLarge(ILogger logger, int limit, string path);
    }
}
