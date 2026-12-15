namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 非对话模型调用的用量记录端口：实现侧尽力而为（失败只告警），绝不阻断索引/检索主链路。
/// <para>与 <see cref="IAiQuotaReserver"/> 分工：配额管限额，本端口管成本归因。</para>
/// </summary>
public interface IAiUsageRecorder
{
    /// <summary>
    /// 记录一次模型调用；<paramref name="startedAtTimestamp"/> 取自 <c>Stopwatch.GetTimestamp()</c>，
    /// <paramref name="success"/> 为 false 时 token 按口径记 0。
    /// </summary>
    Task RecordAsync(long userId, string modelKey, string? modelName, string scene,
        long startedAtTimestamp, int inputTokens, int outputTokens, bool success,
        CancellationToken ct = default);
}
