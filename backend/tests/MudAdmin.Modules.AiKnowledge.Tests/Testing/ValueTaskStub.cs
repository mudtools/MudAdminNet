using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Testing;

/// <summary>
/// 为返回 ValueTask 的替身方法配置返回值：先登记调用并消费该次 ValueTask（CA2012 要求单次消费），
/// 再通过 Returns 把返回值挂接到最后一次调用。
/// </summary>
internal static class ValueTaskStub
{
    public static void ReturnsFor<TResponse>(Func<ValueTask<TResponse>> call,
        Func<NSubstitute.Core.CallInfo, ValueTask<TResponse>> returns)
    {
        _ = call().AsTask();
        default(ValueTask<TResponse>).Returns(returns);
    }
}
