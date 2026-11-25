namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 每日配额原子预留（docs/ai-assistant-remediation-plan.md E-7）：
/// 以 Redis <c>INCR</c> 预扣代替"先查后判"的计数比对，消除并发下的配额超卖；
/// 调用失败/零产出时由调用方 <see cref="ReleaseAsync"/> 归还。
/// <para>
/// 语义变更：配额只计<b>真正产出</b>的调用——模型调用失败不再消耗配额
/// （旧口径失败也写 sys_ai_usage 行并计入，用户"被扣次数却没得到回复"不可理解）。
/// sys_ai_usage 行仍全量落库供运营看板，仅配额判定以本端口为准。
/// Redis 不可用时降级为 sys_ai_usage 当日计数（尽力而为，可能少量超卖）。
/// </para>
/// </summary>
public interface IAiQuotaReserver
{
    /// <summary>
    /// 预扣一次调用额度：<c>dailyQuota</c> &lt;= 0（不限）时直接返回 true 且不留计数。
    /// 返回 false 表示已达上限（内部保证不留下多扣的计数）。
    /// </summary>
    Task<bool> TryReserveAsync(long userId, string modelKey, int dailyQuota, CancellationToken ct = default);

    /// <summary>归还一次预扣（幂等尽力而为；归还到负数会被钳回 0）</summary>
    Task ReleaseAsync(long userId, string modelKey, CancellationToken ct = default);
}
