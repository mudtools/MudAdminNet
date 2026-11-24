using System.Text;

using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Push;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 业务敏感词脱敏中间件（双向）：
/// 1) 输出：非豁免用户看到的 JSON 字符串值中，生效规则的术语替换为别名；
/// 2) 输入：别名还原为真实文本（含已停用规则的别名历史），查询串/表单/JSON 均覆盖；
/// 3) 写守卫：非豁免用户提交生效中的真实术语直接拒绝（先于还原，防止绕过）。
/// 位于 OperLog 内侧：日志记录到的是已脱敏响应；位于 ApiCrypto/响应压缩内侧：改写先于加密与压缩。
/// </summary>
public sealed partial class SensitiveTermMiddleware(
    RequestDelegate next,
    TimeProvider timeProvider,
    ILogger<SensitiveTermMiddleware> logger)
{
    private const int MaxRequestBytes = 256 * 1024;
    private const int MaxResponseBytes = 2 * 1024 * 1024;
    private const string GuardRejectedMessage = "请求包含受保护的敏感内容，已拒绝";
    private const string RequestTooLargeMessage = "请求体超过敏感词处理上限，已拒绝";
    private const string ResponseTooLargeMessage = "响应内容超过敏感词改写上限，已拒绝";

    internal const string RequestRejectedItemKey = "SensitiveTerm.RequestRejected";

    private static readonly HashSet<string> SkippedRootSegments = new(
        ["auth", "install", "mcp", "openapi", "scalar", "health"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> SkippedSegments = new(
        ["export", "exportPdf", "download", "template", "importTemplate", "sse"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> SensitiveFormKeys =
        new(SensitiveFieldMasker.DefaultFields, StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext context, ISensitiveTermRuleSetProvider ruleSetProvider)
    {
        if (ShouldSkip(context.Request.Path)
            || context.GetEndpoint()?.Metadata.GetMetadata<SseEndpointAttribute>() is not null)
        {
            await next(context);
            return;
        }

        var ruleSet = await ruleSetProvider.GetAsync(context.RequestAborted);
        if (ruleSet.IsEmpty)
        {
            await next(context);
            return;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var user = CurrentUserAmbient.Current;

        var activeOutputRules = new List<SensitiveTermRule>();
        var restorePairs = new List<(string From, string To)>();
        foreach (var rule in ruleSet.AllRules)
        {
            var exempt = rule.IsExemptFor(user);
            if (!exempt)
            {
                restorePairs.Add((rule.Alias, rule.Term));
                if (rule.IsEffectiveAt(now))
                {
                    activeOutputRules.Add(rule);
                }
            }
        }

        var outputMatcher = TermAliasMatcher.Create(
            activeOutputRules.Select(static rule => (rule.Term, rule.Alias)));
        var guardMatcher = TermAliasMatcher.Create(
            activeOutputRules.Select(static rule => (rule.Term, rule.Term)));
        var restoreMatcher = TermAliasMatcher.Create(restorePairs);

        if (outputMatcher.IsEmpty && restoreMatcher.IsEmpty)
        {
            await next(context);
            return;
        }

        if (!restoreMatcher.IsEmpty && await RewriteRequestAsync(context, restoreMatcher, guardMatcher))
        {
            return;
        }

        if (outputMatcher.IsEmpty)
        {
            await next(context);
            return;
        }

        await InvokeWithResponseRewriteAsync(context, outputMatcher);
    }

    /// <summary>请求侧：查询串始终还原；写请求体先守卫后还原。返回 true 表示已拒绝并写完响应。</summary>
    private async Task<bool> RewriteRequestAsync(HttpContext context, TermAliasMatcher restoreMatcher,
        TermAliasMatcher guardMatcher)
    {
        RewriteQuery(context.Request, restoreMatcher);

        if (!IsWriteMethod(context.Request.Method) || context.Request.ContentLength == 0)
        {
            return false;
        }

        if (context.Request.HasFormContentType)
        {
            return await RewriteFormAsync(context, restoreMatcher, guardMatcher);
        }

        if (!IsJsonContentType(context.Request.ContentType))
        {
            return false;
        }

        var (body, tooLarge) = await ReadBodyAsync(context.Request);
        if (tooLarge)
        {
            Log.RequestTooLarge(logger, MaxRequestBytes, context.Request.Path.Value ?? string.Empty);
            await RejectAsync(context, RequestTooLargeMessage);
            return true;
        }
        if (body is null or { Length: 0 })
        {
            return false;
        }

        var restored = SensitiveTermJsonRewriter.TryRestoreJson(body, restoreMatcher, guardMatcher,
            out var rewritten, out var guardHit);
        if (guardHit)
        {
            Log.WriteGuardRejectedJson(logger, context.Request.Path.Value ?? string.Empty,
                CurrentUserAmbient.Current?.UserId);
            await RejectAsync(context, GuardRejectedMessage);
            return true;
        }

        if (restored && rewritten is not null)
        {
            await ReplaceBodyAsync(context.Request, rewritten);
        }
        return false;
    }

    private async Task<bool> RewriteFormAsync(HttpContext context, TermAliasMatcher restoreMatcher,
        TermAliasMatcher guardMatcher)
    {
        if (context.Request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true)
        {
            return false;
        }

        var (body, tooLarge) = await ReadBodyAsync(context.Request);
        if (tooLarge)
        {
            Log.RequestTooLarge(logger, MaxRequestBytes, context.Request.Path.Value ?? string.Empty);
            await RejectAsync(context, RequestTooLargeMessage);
            return true;
        }
        if (body is null or { Length: 0 })
        {
            return false;
        }

        var form = new FormCollection(QueryHelpers.ParseQuery(Encoding.UTF8.GetString(body)));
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
                    await RejectAsync(context, GuardRejectedMessage);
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

    private async Task InvokeWithResponseRewriteAsync(HttpContext context, TermAliasMatcher matcher)
    {
        var originalBody = context.Response.Body;
        using var buffer = new BufferedResponseStream(originalBody, MaxResponseBytes);
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        if (buffer.Overflowed)
        {
            if (IsJsonContentType(context.Response.ContentType))
            {
                Log.ResponseOverflowed(logger, MaxResponseBytes, context.Request.Path.Value ?? string.Empty);
            }
            await originalBody.FlushAsync(context.RequestAborted);
            return;
        }

        var bytes = buffer.WrittenMemory;
        if (bytes.Length == 0 || !ShouldRewriteResponse(context.Response) || !matcher.MayMatch(bytes.Span))
        {
            await originalBody.WriteAsync(bytes, context.RequestAborted);
            await originalBody.FlushAsync(context.RequestAborted);
            return;
        }

        if (!SensitiveTermJsonRewriter.TryRewriteJson(bytes.Span, matcher, MaxResponseBytes,
                out var rewritten, out var outputTooLarge))
        {
            if (outputTooLarge)
            {
                Log.ResponseRewriteTooLarge(logger, MaxResponseBytes, context.Request.Path.Value ?? string.Empty);
                await RejectResponseAsync(context);
                return;
            }

            await originalBody.WriteAsync(bytes, context.RequestAborted);
            await originalBody.FlushAsync(context.RequestAborted);
            return;
        }

        if (!context.Response.HasStarted && context.Response.ContentLength.HasValue)
        {
            context.Response.ContentLength = rewritten.Length;
        }
        await originalBody.WriteAsync(rewritten, context.RequestAborted);
        await originalBody.FlushAsync(context.RequestAborted);
    }

    private static async Task<(byte[]? Body, bool TooLarge)> ReadBodyAsync(HttpRequest request)
    {
        if (request.ContentLength is > MaxRequestBytes)
        {
            return (null, true);
        }

        request.EnableBuffering(MaxRequestBytes);
        using var memory = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await request.Body.ReadAsync(chunk.AsMemory(), request.HttpContext.RequestAborted);
            if (read == 0)
            {
                break;
            }
            if (memory.Length + read > MaxRequestBytes)
            {
                request.Body.Position = 0;
                return (null, true);
            }
            memory.Write(chunk, 0, read);
        }
        request.Body.Position = 0;
        return (memory.ToArray(), false);
    }

    private static async Task ReplaceBodyAsync(HttpRequest request, byte[] body)
    {
        var previous = request.Body;
        request.Body = new MemoryStream(body, writable: false);
        request.ContentLength = body.Length;
        await previous.DisposeAsync();
    }

    private static async Task RejectAsync(HttpContext context, string message)
    {
        context.Items[RequestRejectedItemKey] = true;
        context.Items[OperLogConstants.ErrorItemKey] = message;
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(R.Fail(HttpStatus.BadRequest, message), context.RequestAborted);
    }

    private static async Task RejectResponseAsync(HttpContext context)
    {
        context.Items[OperLogConstants.ErrorItemKey] = ResponseTooLargeMessage;
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentLength = null;
        await context.Response.WriteAsJsonAsync(R.Fail(HttpStatus.Error, ResponseTooLargeMessage),
            context.RequestAborted);
    }

    private static bool IsWriteMethod(string method)
        => HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method);

    private static bool IsJsonContentType(string? contentType)
        => MediaTypeHeaderValue.TryParse(contentType, out var mediaType)
           && (mediaType.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
               || mediaType.MediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    private static bool ShouldRewriteResponse(HttpResponse response)
    {
        if (response.StatusCode is 204 or 206 or 304)
        {
            return false;
        }
        // 响应压缩在外层：Content-Encoding 可能已由压缩中间件写入，改写仍应发生（写入压缩流后由其编码）
        if (response.Headers.ContentDisposition.Count > 0)
        {
            return false;
        }
        return IsJsonContentType(response.ContentType);
    }

    private static bool ShouldSkip(PathString path)
    {
        var value = path.Value;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var segments = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return false;
        }
        if (SkippedRootSegments.Contains(segments[0]) || SkippedSegments.Contains(segments[0]))
        {
            return true;
        }

        if (segments.Length >= 2
            && segments[0].Equals("system", StringComparison.OrdinalIgnoreCase)
            && segments[1].Equals("sensitive-term", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return segments.Any(SkippedSegments.Contains);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "敏感词写守卫拒绝请求：{Path}（用户 {UserId}）")]
        public static partial void WriteGuardRejectedJson(ILogger logger, string path, long? userId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "敏感词写守卫拒绝表单请求：{Path}")]
        public static partial void WriteGuardRejectedForm(ILogger logger, string path);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "敏感词改写跳过：JSON 响应超过 {Limit} 字节，已原样透传（{Path}）")]
        public static partial void ResponseOverflowed(ILogger logger, int limit, string path);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "敏感词处理拒绝：请求体超过 {Limit} 字节（{Path}）")]
        public static partial void RequestTooLarge(ILogger logger, int limit, string path);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "敏感词处理拒绝：改写结果超过 {Limit} 字节（{Path}）")]
        public static partial void ResponseRewriteTooLarge(ILogger logger, int limit, string path);
    }

    /// <summary>
    /// 响应缓冲：JSON 改写需要完整报文；超过上限立即把已缓冲前缀转发到内层流并转为透传，
    /// 避免大响应/文件下载被整体缓存。
    /// </summary>
    private sealed class BufferedResponseStream(Stream inner, int limit) : Stream
    {
        private readonly MemoryStream _buffer = new();

        public bool Overflowed { get; private set; }

        public ReadOnlyMemory<byte> WrittenMemory => _buffer.GetBuffer().AsMemory(0, (int)_buffer.Length);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => _buffer.Length;

        public override long Position
        {
            get => _buffer.Position;
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
            => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Overflowed)
            {
                inner.Write(buffer);
                return;
            }

            if (_buffer.Length + buffer.Length > limit)
            {
                Overflowed = true;
                _buffer.WriteTo(inner);
                _buffer.SetLength(0);
                inner.Write(buffer);
                return;
            }

            _buffer.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Overflowed)
            {
                await inner.WriteAsync(buffer, cancellationToken);
                return;
            }

            if (_buffer.Length + buffer.Length > limit)
            {
                Overflowed = true;
                await inner.WriteAsync(_buffer.GetBuffer().AsMemory(0, (int)_buffer.Length), cancellationToken);
                _buffer.SetLength(0);
                await inner.WriteAsync(buffer, cancellationToken);
                return;
            }

            await _buffer.WriteAsync(buffer, cancellationToken);
        }

        public override void Flush()
        {
            if (Overflowed)
            {
                inner.Flush();
            }
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
            => Overflowed ? inner.FlushAsync(cancellationToken) : Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _buffer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
