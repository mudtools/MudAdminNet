using Microsoft.Net.Http.Headers;

using MudAdmin.Api.OperLog;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Middleware;

/// <summary>敏感词响应侧：缓冲 JSON、匹配后改写，超限原样透传或拒绝。</summary>
public sealed partial class SensitiveTermResponseRewriter(ILogger<SensitiveTermResponseRewriter> logger)
{
    private const int MaxResponseBytes = 2 * 1024 * 1024;
    private const string ResponseTooLargeMessage = "响应内容超过敏感词改写上限，已拒绝";

    internal async Task InvokeAsync(HttpContext context, TermAliasMatcher matcher, RequestDelegate next,
        CancellationToken ct)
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
            await originalBody.FlushAsync(ct);
            return;
        }

        var bytes = buffer.WrittenMemory;
        if (bytes.Length == 0 || !ShouldRewriteResponse(context.Response) || !matcher.MayMatch(bytes.Span))
        {
            await originalBody.WriteAsync(bytes, ct);
            await originalBody.FlushAsync(ct);
            return;
        }

        if (!SensitiveTermJsonRewriter.TryRewriteJson(bytes.Span, matcher, MaxResponseBytes,
                out var rewritten, out var outputTooLarge))
        {
            if (outputTooLarge)
            {
                Log.ResponseRewriteTooLarge(logger, MaxResponseBytes, context.Request.Path.Value ?? string.Empty);
                await RejectResponseAsync(context, ct);
                return;
            }

            await originalBody.WriteAsync(bytes, ct);
            await originalBody.FlushAsync(ct);
            return;
        }

        if (!context.Response.HasStarted && context.Response.ContentLength.HasValue)
        {
            context.Response.ContentLength = rewritten.Length;
        }
        await originalBody.WriteAsync(rewritten, ct);
        await originalBody.FlushAsync(ct);
    }

    private static async Task RejectResponseAsync(HttpContext context, CancellationToken ct)
    {
        OperLogOutcome.MarkFailure(context, ResponseTooLargeMessage);
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentLength = null;
        await context.Response.WriteAsJsonAsync(R.Fail(HttpStatus.Error, ResponseTooLargeMessage), ct);
    }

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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "敏感词改写跳过：JSON 响应超过 {Limit} 字节，已原样透传（{Path}）")]
        public static partial void ResponseOverflowed(ILogger logger, int limit, string path);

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
