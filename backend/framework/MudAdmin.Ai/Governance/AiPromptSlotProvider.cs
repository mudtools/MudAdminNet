using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Governance;

/// <summary>
/// 平台槽位提示词解析（docs/需求说明-05-AI.md §5.1.2）：读提示词资产 → 缓存 60 秒 → 异常/缺失返回 null。
/// <para>
/// <b>失败语义</b>：资产不存在、正文空白、读取异常、部署熔断（<c>Ai:PromptSlots:Enabled=false</c>）
/// 一律返回 <c>null</c>，由调用方回退 <see cref="AiPromptSlots.BuiltIn"/>。
/// 治理面故障绝不冒泡到对话链路（I-2）。
/// </para>
/// </summary>
public sealed partial class AiPromptSlotProvider(
    ISysAiPromptRepository repository,
    AiPromptSlotCache cache,
    IOptionsMonitor<AiOptions> options,
    ILogger<AiPromptSlotProvider> logger) : IAiPromptSlotProvider
{
    public async Task<string?> ResolveAsync(string slotKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slotKey))
        {
            return null;
        }

        // 熔断开关热读：置 false 后 1 个请求内全部回退内置常量，无需重启
        if (!options.CurrentValue.PromptSlots.Enabled)
        {
            return null;
        }

        var key = slotKey.Trim();
        if (cache.TryGet(key, out var cached))
        {
            return cached;
        }

        try
        {
            var prompt = await repository.GetByKeyAsync(key, ct);
            var content = string.IsNullOrWhiteSpace(prompt?.Content) ? null : prompt.Content;
            if (prompt is not null && content is null)
            {
                Log.LogEmptyContent(logger, key);
            }

            cache.Set(key, content);
            return content;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 调用方（用户）中止：随主流程终止
            throw;
        }
        catch (Exception ex)
        {
            // 不缓存异常结果：下一次请求重试；本次回退内置指令
            Log.LogResolveFailed(logger, key, ex);
            return null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "槽位提示词 {SlotKey} 正文为空，已回退内置指令")]
        public static partial void LogEmptyContent(ILogger logger, string slotKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "槽位提示词 {SlotKey} 读取失败，本次已回退内置指令")]
        public static partial void LogResolveFailed(ILogger logger, string slotKey, Exception exception);
    }
}
