using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 工具并发隔离门：只读工具受 <see cref="SemaphoreSlim"/> 并发上限约束；
/// 写文件、代码执行与出站网络访问三类共用一把单飞串行门，按到达顺序执行。
/// 生命周期绑定单次尝试作用域，跨尝试互不共享信号量。
/// </summary>
public sealed class AiToolConcurrencyGate : IDisposable
{
    private readonly SemaphoreSlim _readOnlyGate;
    private readonly SemaphoreSlim _serialGate = new(1, 1);

    public AiToolConcurrencyGate(int maxParallelReadOnly)
    {
        var parallel = Math.Clamp(maxParallelReadOnly, 1, 64);
        _readOnlyGate = new SemaphoreSlim(parallel, parallel);
    }

    public async Task<T> InvokeAsync<T>(AiToolCapability capability, Func<CancellationToken, Task<T>> action,
        CancellationToken ct)
    {
        var gate = capability == AiToolCapability.ReadOnly ? _readOnlyGate : _serialGate;
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await action(ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        _readOnlyGate.Dispose();
        _serialGate.Dispose();
    }
}
