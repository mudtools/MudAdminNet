namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 并发闸门：包装 <see cref="SemaphoreSlim"/>，把同步推理（P/Invoke）的并发度钳制在配置上限内。
/// OCR 与版面分析各自持有一个实例；进入用 <see cref="WaitAsync"/> / <see cref="RunAsync"/>，释放次数必须不多于进入次数。
/// </summary>
internal sealed class ConcurrencyGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore;

    public ConcurrencyGate(int concurrency)
    {
        _semaphore = new SemaphoreSlim(Math.Max(1, concurrency), Math.Max(1, concurrency));
    }

    /// <summary>进入闸门：已满时等待；<cancellationToken</c> 触发时抛 <see cref="OperationCanceledException"/>。</summary>
    public Task WaitAsync(CancellationToken ct) => _semaphore.WaitAsync(ct);

    /// <summary>释放一次进入额度；超过进入次数抛 <see cref="SemaphoreFullException"/>。</summary>
    public void Release() => _semaphore.Release();

    /// <summary>在闸门内执行一次同步委托（推理为 P/Invoke），无论成功失败都恰好释放一次。</summary>
    public async Task Run(Action action, CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            action();
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>在闸门内执行一次同步委托并带回返回值，无论成功失败都恰好释放一次。</summary>
    public async Task<T> Run<T>(Func<T> action, CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return action();
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>在闸门内执行一次委托，无论成功失败都恰好释放一次。</summary>
    public async Task RunAsync(Func<Task> action, CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>在闸门内执行一次委托并带回返回值，无论成功失败都恰好释放一次。</summary>
    public async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public void Dispose() => _semaphore.Dispose();
}
