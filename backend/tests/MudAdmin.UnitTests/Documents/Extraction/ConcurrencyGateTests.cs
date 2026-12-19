using MudAdmin.Documents.Extraction;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// <see cref="ConcurrencyGate"/> 直测：并发上限、异常路径释放平衡、超额释放拦截、重复 Dispose 安全。
/// 闸门是 OCR / 版面两条推理链的公共限流件，释放失衡会直接表现为「推理卡死」或「信号量耗尽」。
/// </summary>
public sealed class ConcurrencyGateTests
{
    [Fact]
    public async Task 并发上限应钳制同时在场数()
    {
        using var gate = new ConcurrencyGate(1);
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = gate.RunAsync(async () =>
        {
            firstEntered.SetResult();
            await releaseFirst.Task;
        }, CancellationToken.None);
        await firstEntered.Task;

        var second = gate.Run(() => secondEntered.SetResult(), CancellationToken.None);
        Assert.False(secondEntered.Task.IsCompleted);

        releaseFirst.SetResult();
        await Task.WhenAll(first, second);

        Assert.True(secondEntered.Task.IsCompleted);
    }

    [Fact]
    public async Task 多档位应按配置放行对应并发数()
    {
        using var gate = new ConcurrencyGate(3);
        var inside = 0;
        var peak = 0;
        var tasks = Enumerable.Range(0, 9).Select(_ => Task.Run(async () =>
        {
            await gate.Run(() =>
            {
                var current = Interlocked.Increment(ref inside);
                UpdatePeak(current);
                Thread.Sleep(10);
                Interlocked.Decrement(ref inside);
            }, CancellationToken.None);
        })).ToArray();

        await Task.WhenAll(tasks);

        Assert.Equal(0, inside);
        Assert.True(peak <= 3, $"并发峰值 {peak} 超过上限 3");

        void UpdatePeak(int current)
        {
            while (true)
            {
                var max = Volatile.Read(ref peak);
                if (current <= max || Interlocked.CompareExchange(ref peak, current, max) == max)
                {
                    return;
                }
            }
        }
    }

    [Fact]
    public async Task 委托抛异常也应恰好释放一次()
    {
        using var gate = new ConcurrencyGate(1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.Run(() => throw new InvalidOperationException("boom"),
            CancellationToken.None));

        // 异常路径若泄漏额度，WaitAsync 会返回未完成任务；能同步完成说明额度已归还
        var reenter = gate.WaitAsync(CancellationToken.None);
        Assert.True(reenter.IsCompletedSuccessfully);
        await reenter;
        gate.Release();
    }

    [Fact]
    public async Task 取消进入应抛OperationCanceled且不消耗额度()
    {
        using var gate = new ConcurrencyGate(1);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await gate.WaitAsync(CancellationToken.None);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.WaitAsync(cts.Token));
        gate.Release();

        var entered = gate.WaitAsync(CancellationToken.None);
        Assert.True(entered.IsCompletedSuccessfully);
        await entered;
    }

    [Fact]
    public async Task 释放次数超过进入次数应抛SemaphoreFullException()
    {
        using var gate = new ConcurrencyGate(1);
        await gate.WaitAsync(CancellationToken.None);
        gate.Release();

        Assert.Throws<SemaphoreFullException>(() => gate.Release());
    }

    [Fact]
    public async Task 重复Dispose应安全且释放后不可再进入()
    {
        var gate = new ConcurrencyGate(1);
        gate.Dispose();
        gate.Dispose();

        await Assert.ThrowsAnyAsync<ObjectDisposedException>(() => gate.WaitAsync(CancellationToken.None));
    }

    [Fact]
    public async Task 非法并发数应至少按一放行()
    {
        using var gate = new ConcurrencyGate(0);

        Assert.Equal(1, await gate.Run(() => 1, CancellationToken.None));
    }
}
