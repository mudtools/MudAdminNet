using MudAdmin.AI.Middleware;
using MudAdmin.Application.AI.Ports;

namespace MudAdmin.UnitTests.AI.Middleware;

public sealed class AiToolConcurrencyGateTests
{
    [Fact]
    public async Task 只读工具并发峰值不超过配置上限且能并发执行()
    {
        using var gate = new AiToolConcurrencyGate(maxParallelReadOnly: 2);
        var current = 0;
        var peak = 0;
        var sync = new object();

        var tasks = Enumerable.Range(0, 12).Select(_ => gate.InvokeAsync(AiToolCapability.ReadOnly, async _ =>
        {
            lock (sync)
            {
                current++;
                peak = Math.Max(peak, current);
            }

            await Task.Delay(30, CancellationToken.None);
            lock (sync)
            {
                current--;
            }

            return true;
        }, CancellationToken.None)).ToArray();

        await Task.WhenAll(tasks);
        Assert.Equal(2, peak);
        Assert.Equal(0, current);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    public async Task 只读并发上限小于1时收敛为单飞(int configured, int expectedPeak)
    {
        using var gate = new AiToolConcurrencyGate(configured);
        var current = 0;
        var peak = 0;
        var sync = new object();

        var tasks = Enumerable.Range(0, 6).Select(_ => gate.InvokeAsync(AiToolCapability.ReadOnly, async _ =>
        {
            lock (sync)
            {
                current++;
                peak = Math.Max(peak, current);
            }

            await Task.Delay(20, CancellationToken.None);
            lock (sync)
            {
                current--;
            }

            return true;
        }, CancellationToken.None)).ToArray();

        await Task.WhenAll(tasks);
        Assert.Equal(expectedPeak, peak);
    }

    [Fact]
    public async Task 写文件代码执行与网络三类能力共用串行门互斥执行()
    {
        using var gate = new AiToolConcurrencyGate(maxParallelReadOnly: 4);
        var capabilities = new[]
        {
            AiToolCapability.WritesFiles,
            AiToolCapability.ExecutesCode,
            AiToolCapability.Network,
            AiToolCapability.WritesFiles,
            AiToolCapability.ExecutesCode,
            AiToolCapability.Network,
            AiToolCapability.WritesFiles,
            AiToolCapability.ExecutesCode
        };
        var current = 0;
        var peak = 0;
        var sync = new object();

        var tasks = capabilities.Select(capability => gate.InvokeAsync(capability, async _ =>
        {
            lock (sync)
            {
                current++;
                peak = Math.Max(peak, current);
            }

            await Task.Delay(20, CancellationToken.None);
            lock (sync)
            {
                current--;
            }

            return true;
        }, CancellationToken.None)).ToArray();

        await Task.WhenAll(tasks);
        Assert.Equal(1, peak);
    }

    [Fact]
    public async Task 执行体抛异常后释放信号量后续调用不被卡死()
    {
        using var gate = new AiToolConcurrencyGate(maxParallelReadOnly: 1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.InvokeAsync<int>(
            AiToolCapability.ReadOnly, _ => throw new InvalidOperationException("业务失败"),
            CancellationToken.None));

        var result = await gate.InvokeAsync(AiToolCapability.ReadOnly,
            _ => Task.FromResult(42), CancellationToken.None);
        Assert.Equal(42, result);
    }

    [Fact]
    public async Task 等待期间取消令牌触发时不执行动作()
    {
        using var gate = new AiToolConcurrencyGate(maxParallelReadOnly: 1);
        using var cts = new CancellationTokenSource();
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = gate.InvokeAsync(AiToolCapability.ReadOnly, async _ =>
        {
            firstEntered.TrySetResult();
            await releaseFirst.Task;
            return 1;
        }, CancellationToken.None);

        await firstEntered.Task;
        var second = gate.InvokeAsync<int>(AiToolCapability.ReadOnly,
            _ => Task.FromResult(2), cts.Token);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        releaseFirst.TrySetResult();
        Assert.Equal(1, await first);
    }
}
