using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 节点级重试策略：默认 maxAttempts=1 表示不重试（与未声明行为一致）。
/// 仅允许 LLM、只读 Agent（allowWriteTools=false）与 Retrieval 声明。
/// </summary>
public sealed record RetryPolicy(
    int MaxAttempts = 1,
    int InitialDelayMs = 200,
    double BackoffFactor = 2.0,
    IReadOnlyList<string>? RetryOn = null)
{
    public const int DefaultInitialDelayMs = 200;
    public const double DefaultBackoffFactor = 2.0;

    /// <summary>retryOn 缺省或运行期为空时的默认错误码集合。</summary>
    public static readonly IReadOnlyList<string> DefaultRetryOn =
    [
        AiOrchestrationRunCodes.NodeTimeout,
        AiOrchestrationRunCodes.NodeFailed
    ];

    /// <summary>允许触发节点重试的错误码白名单。</summary>
    public static readonly IReadOnlySet<string> AllowedRetryCodes =
        new HashSet<string>(DefaultRetryOn, StringComparer.Ordinal);

    private static readonly HashSet<string> AllowedNodeTypes =
        new HashSet<string>(StringComparer.Ordinal)
        {
            AiNodeTypes.Llm, AiNodeTypes.Agent, AiNodeTypes.Retrieval
        };

    /// <summary>运行期生效的重试错误码集合（空列表按默认两者处理）。</summary>
    public IReadOnlyList<string> EffectiveRetryOn =>
        RetryOn is { Count: > 0 } ? RetryOn : DefaultRetryOn;

    /// <summary>节点类型与写工具约束是否允许声明节点重试。</summary>
    public static bool IsNodeTypeAllowed(string nodeType)
        => nodeType is not null && AllowedNodeTypes.Contains(nodeType);

    /// <summary>从编译节点参数解析重试策略；未声明或节点类型不允许时返回默认不重试策略。</summary>
    public static RetryPolicy FromNode(AiCompiledNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Params is not { ValueKind: JsonValueKind.Object } parameters
            || !parameters.TryGetProperty("retryPolicy", out var policy)
            || policy.ValueKind != JsonValueKind.Object)
        {
            return new RetryPolicy();
        }

        if (node.Type == AiNodeTypes.Agent
            && node.Params.Value.TryGetProperty("allowWriteTools", out var allowWrite)
            && allowWrite.ValueKind == JsonValueKind.True)
        {
            return new RetryPolicy();
        }

        if (!IsNodeTypeAllowed(node.Type))
        {
            return new RetryPolicy();
        }

        var maxAttempts = 1;
        if (policy.TryGetProperty("maxAttempts", out var attempts)
            && attempts.ValueKind == JsonValueKind.Number && attempts.TryGetInt32(out var parsedAttempts))
        {
            maxAttempts = Math.Clamp(parsedAttempts, 1, 5);
        }

        var initialDelayMs = DefaultInitialDelayMs;
        if (policy.TryGetProperty("initialDelayMs", out var delay)
            && delay.ValueKind == JsonValueKind.Number && delay.TryGetInt32(out var parsedDelay))
        {
            initialDelayMs = Math.Clamp(parsedDelay, 0, 5000);
        }

        var backoffFactor = DefaultBackoffFactor;
        if (policy.TryGetProperty("backoffFactor", out var factor)
            && factor.ValueKind == JsonValueKind.Number && factor.TryGetDouble(out var parsedFactor)
            && double.IsFinite(parsedFactor))
        {
            backoffFactor = Math.Clamp(parsedFactor, 1.0, 4.0);
        }

        IReadOnlyList<string>? retryOn = null;
        if (policy.TryGetProperty("retryOn", out var retryOnElement)
            && retryOnElement.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>();
            foreach (var item in retryOnElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String
                    && item.GetString() is { } code
                    && AllowedRetryCodes.Contains(code))
                {
                    list.Add(code);
                }
            }

            retryOn = list;
        }

        return new RetryPolicy(maxAttempts, initialDelayMs, backoffFactor, retryOn);
    }

    /// <summary>计算第 retryIndex 次重试（从 1 开始）前的指数退避毫秒数。</summary>
    public int BackoffDelayMs(int retryIndex)
    {
        if (InitialDelayMs <= 0)
        {
            return 0;
        }

        var value = InitialDelayMs * Math.Pow(BackoffFactor, Math.Max(0, retryIndex - 1));
        return value >= int.MaxValue ? int.MaxValue : (int)Math.Round(value);
    }
}
