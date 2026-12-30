namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 交互运行句柄的异步流上下文：控制器登记后绑定到本次请求，规划/引擎/护栏在安全边界读取。
/// <para>
/// AsyncLocal 跨 await 向下流动，不在异步流之间隐式回传（子轮由规划阶段显式排除）；
/// 仅承载交互运行句柄，Push 长任务句柄不进入本上下文。
/// </para>
/// </summary>
public static class AiChatRunFlow
{
    private static readonly AsyncLocal<IAiTurnRunHandle?> CurrentHandle = new();

    /// <summary>当前异步流上的交互运行句柄；未绑定为 null。</summary>
    public static IAiTurnRunHandle? Current => CurrentHandle.Value;

    /// <summary>绑定句柄并返回还原作用域（using 收口时恢复父级值）。</summary>
    public static IDisposable Bind(IAiTurnRunHandle? handle)
    {
        var previous = CurrentHandle.Value;
        CurrentHandle.Value = handle;
        return new RestoreScope(previous);
    }

    private sealed class RestoreScope(IAiTurnRunHandle? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                CurrentHandle.Value = previous;
                _disposed = true;
            }
        }
    }
}
