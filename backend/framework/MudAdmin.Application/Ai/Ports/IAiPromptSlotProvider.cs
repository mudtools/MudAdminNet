namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 平台槽位提示词解析端口（docs/需求说明-05-AI.md §5.1.2）：
/// <para>
/// 返回资产正文；资产不存在、正文为空、读取异常或部署熔断一律返回 <c>null</c>，
/// 由调用方回退内置常量（<c>AiPromptSlots.BuiltIn</c>）。
/// <b>实现方不得抛出</b>——治理面故障不能击穿对话链路。
/// </para>
/// </summary>
public interface IAiPromptSlotProvider
{
    /// <summary>解析槽位正文；不可用返回 null（调用方回退内置指令）。</summary>
    Task<string?> ResolveAsync(string slotKey, CancellationToken ct = default);
}
