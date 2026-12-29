using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 降级目标解析：沿发布快照有序链取第一个存在、启用且同为 Chat 的模型；
/// 链上节点不可用只告警跳过，全部不可用返回 null，由调用方终止本跳。
/// </summary>
internal sealed partial class AiModelFallbackResolver(
    IAiModelRegistry modelRegistry,
    ILogger<AiModelFallbackResolver> logger)
{
    public async Task<AiModelDescriptor?> ResolveAsync(AiModelDescriptor model, CancellationToken ct)
    {
        foreach (var key in model.FallbackChain ?? [])
        {
            var fallback = await modelRegistry.FindAsync(key, ct);
            if (fallback is null
                || !string.Equals(fallback.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
            {
                Log.LogFallbackUnavailable(logger, model.ModelKey, key);
                continue;
            }

            return fallback;
        }

        return null;
    }

    /// <summary>按显式模型键解析启用且同类型为 Chat 的模型；未配置或不可用返回 null（由调用方回退本轮模型）。</summary>
    public async Task<AiModelDescriptor?> ResolveByKeyAsync(string? modelKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return null;
        }

        var found = await modelRegistry.FindAsync(modelKey.Trim(), ct);
        if (found is null || !string.Equals(found.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
        {
            Log.LogExplicitModelUnavailable(logger, modelKey);
            return null;
        }

        return found;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 模型 {ModelKey} 配置的降级模型 {FallbackKey} 不可用（已停用或删除），本次不降级")]
        public static partial void LogFallbackUnavailable(ILogger logger, string? modelKey, string fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "配置的独立模型 {ModelKey} 不可用（已停用、非聊天类型或删除），回退本轮模型")]
        public static partial void LogExplicitModelUnavailable(ILogger logger, string modelKey);
    }
}
