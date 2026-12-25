using System.Net;

namespace MudAdmin.Http.Outbound;

/// <summary>
/// 响应体上限护栏：把响应内容包成有界流，读取超过登记上限即失败，
/// 防止超大响应撑爆内存（流式响应同样按累计读取量计数）。
/// </summary>
internal sealed class ResponseSizeCapHandler(HttpMessageHandler inner, string clientKey, int maxResponseBytes)
    : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Content is null)
        {
            return response;
        }

        var original = response.Content;
        var bounded = await original.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        response.Content = new StreamContent(new CappedStream(bounded, clientKey, maxResponseBytes));
        return response;
    }
}

/// <summary>有界流：累计读取超过上限即抛 <see cref="IOException"/>；透传其余流语义。</summary>
internal sealed class CappedStream(Stream inner, string clientKey, long maxBytes) : Stream
{
    private long _read;

    public override bool CanRead => inner.CanRead;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Track(read);
        return read;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = inner.Read(buffer, offset, count);
        Track(read);
        return read;
    }

    public override void Flush() => inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    private void Track(int read)
    {
        _read += read;
        if (_read > maxBytes)
        {
            throw new IOException($"出站响应体超过登记上限（{maxBytes} 字节）：{clientKey}");
        }
    }
}
