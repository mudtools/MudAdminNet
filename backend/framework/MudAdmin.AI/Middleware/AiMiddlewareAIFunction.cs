using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 中间件管道下的工具函数包装：元数据完整转发给内层函数，调用统一走
/// <see cref="AiMiddlewarePipeline"/> 组合出的洋葱（超时/审批/限流/削减/遥测）。
/// 替代旧的内联护栏装饰器，轮级状态全部经 <see cref="AiToolInvocation"/> 与
/// <see cref="AiTurnAttemptScope"/> 传递，本类不持有任何可变字段。
/// </summary>
internal sealed class AiMiddlewareAIFunction(
    AiToolDescriptor descriptor,
    AIFunction inner,
    Func<AiToolInvocation, CancellationToken, ValueTask<AiToolExecution>> invoker) : AIFunction
{
    public override string Name => inner.Name;

    public override string Description => inner.Description;

    public override MethodInfo? UnderlyingMethod => inner.UnderlyingMethod;

    public override JsonSerializerOptions JsonSerializerOptions => inner.JsonSerializerOptions;

    public override JsonElement JsonSchema => inner.JsonSchema;

    public override JsonElement? ReturnJsonSchema => inner.ReturnJsonSchema;

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => inner.AdditionalProperties;

    protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments,
        CancellationToken cancellationToken)
        => InvokeWrappedAsync(arguments, cancellationToken);

    private async ValueTask<object?> InvokeWrappedAsync(AIFunctionArguments arguments, CancellationToken ct)
    {
        var execution = await invoker(new AiToolInvocation(descriptor, inner, arguments), ct)
            .ConfigureAwait(false);
        return execution.Result;
    }
}
