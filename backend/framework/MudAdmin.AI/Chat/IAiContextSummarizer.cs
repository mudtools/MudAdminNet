using MudAdmin.Application.AI.Ports;
using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Chat;

/// <summary>摘要端口（便于单测打桩；实现见 <see cref="AiContextSummarizer"/>）</summary>
public interface IAiContextSummarizer
{
    /// <summary>
    /// 生成摘要；失败返回 null（调用方回退规则拼接）。
    /// <paramref name="maxChars"/> 为本次允许的摘要硬上限（null 用实现内常量），最终长度取小。
    /// </summary>
    Task<string?> SummarizeAsync(AiModelDescriptor model, IReadOnlyList<AiChatHistoryMessage> dropped,
        int? maxChars = null, CancellationToken ct = default);
}
