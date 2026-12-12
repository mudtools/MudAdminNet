using System.Text;

using Microsoft.AspNetCore.Http;

using MudAdmin.Api.Push;

namespace MudAdmin.IntegrationTests.Sse;

/// <summary>
/// SSE 连接生命周期（D1/D9 回归红线）：
/// 关闭动作必须让等待方在有限时间内完成、关闭后写帧不得抛异常、并发写不得交错、
/// 写入取消不得留下半帧、写失败必须自动进入关闭状态。
/// </summary>
[Trait("Category", "Component")]
public class SseClientLifecycleTests
{
    private static SseClient NewClient(out MemoryStream body, CancellationToken requestAborted = default)
    {
        body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        var identity = new SseConnectionIdentity(1L, "t1", "c1", DateTimeOffset.UnixEpoch);
        return SseClient.BeginAsync(context.Response, identity, requestAborted).GetAwaiter().GetResult();
    }

    private static string Read(MemoryStream body) => Encoding.UTF8.GetString(body.ToArray());

    [Fact]
    public async Task 发送关闭帧后等待方应立即完成()
    {
        var client = NewClient(out var body);
        var waiting = client.WaitForCloseAsync();

        await client.CloseAsync(PushFrame.KickedEvent, """{"reason":"kicked"}""");

        await waiting.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(client.IsClosed);
        Assert.Contains("event: kicked\ndata: {\"reason\":\"kicked\"}\n\n", Read(body));
    }

    [Fact]
    public async Task 关闭后写帧应返回失败且不抛异常()
    {
        var client = NewClient(out var body);
        await client.CloseAsync(PushFrame.RevokedEvent, """{"reason":"revoked"}""");
        var length = body.Length;

        Assert.False(await client.SendEventAsync("message", "{}"));
        Assert.False(await client.SendCommentAsync("heartbeat"));
        Assert.Equal(length, body.Length);
    }

    [Fact]
    public async Task 重复关闭应幂等()
    {
        var client = NewClient(out _);

        client.Close();
        await client.CloseAsync(PushFrame.KickedEvent, "{}");
        await client.CloseAsync(null, null);

        await client.WaitForCloseAsync().WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(client.IsClosed);
    }

    [Fact]
    public async Task 并发写同一连接不得交错出半帧()
    {
        var client = NewClient(out var body);

        var writers = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < 100; i++)
            {
                await client.SendEventAsync("message", "{}");
            }
        }));

        await Task.WhenAll(writers);

        var text = Read(body);
        Assert.Equal(200, CountOccurrences(text, "event: message\ndata: {}\n\n"));
        Assert.EndsWith("\n\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 请求中止后写帧应失败且保持完整帧()
    {
        using var aborted = new CancellationTokenSource();
        var client = NewClient(out var body, aborted.Token);
        await client.SendEventAsync("message", "{\"a\":1}");
        var before = Read(body);

        await aborted.CancelAsync();

        Assert.False(await client.SendEventAsync("message", "{\"a\":2}"));
        Assert.True(client.IsClosed);
        Assert.Equal(before, Read(body));
        Assert.EndsWith("\n\n", before, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 写失败应自动关闭连接且不再抛出()
    {
        var context = new DefaultHttpContext { Response = { Body = new ThrowingStream() } };
        var client = await SseClient.BeginAsync(context.Response,
            new SseConnectionIdentity(1L, "t1", "c1", DateTimeOffset.UnixEpoch), CancellationToken.None);

        Assert.False(await client.SendEventAsync("message", "{}"));
        Assert.True(client.IsClosed);
        await client.WaitForCloseAsync().WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task 业务消息携带消息ID时按SSE规范输出id字段()
    {
        var client = NewClient(out var body);

        await client.SendMessageAsync("{\"message\":\"hi\"}", 123);

        Assert.StartsWith("id: 123\nevent: message\ndata: {\"message\":\"hi\"}\n\n", Read(body));
    }

    [Fact]
    public async Task 匿名流不参与推送会话()
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };

        var client = await SseClient.BeginStreamAsync(context.Response, CancellationToken.None,
            CancellationToken.None);

        Assert.Equal(0L, client.UserId);
        Assert.Equal(string.Empty, client.Token);
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    /// <summary>模拟对端已断开：任何写入都抛 IOException</summary>
    private sealed class ThrowingStream : MemoryStream
    {
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Task.FromException(new IOException("对端已断开"));

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromException(new IOException("对端已断开"));
    }
}
