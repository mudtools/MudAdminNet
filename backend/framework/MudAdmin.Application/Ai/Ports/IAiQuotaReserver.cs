using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 每日额度原子预留（docs/需求说明-05-AI.md FR-7）：
/// 以 Redis <c>INCR</c>/<c>INCRBY</c> 预扣代替"先查后判"，消除并发下的超卖；调用失败/零产出时由调用方归还。
/// <para>
/// 双维度独立判定：次数与 token 任一超限即拒绝；0 = 不限（该维度不占计数）。
/// 输入 token 调用前预扣，输出 token 调用成功后按上游实返 <see cref="RecordOutputAsync"/> 追加。
/// sys_ai_usage 行仍全量落库供运营看板，仅配额判定以本端口为准。
/// Redis 不可用时降级为 sys_ai_usage 当日计数（尽力而为，可能少量超卖）。
/// </para>
/// </summary>
public interface IAiQuotaReserver
{
    /// <summary>
    /// 预扣一次调用额度（次数 +1、token += <paramref name="inputTokens"/>）。
    /// 返回结果携带是否放行与拒绝维度（call/token）及剩余量；拒绝时不留计数。
    /// </summary>
    Task<AiQuotaReserveResult> TryReserveAsync(long userId, string modelKey, AiQuotaLimit limit,
        int inputTokens, CancellationToken ct = default);

    /// <summary>
    /// 归还一次预扣：次数 -1、token 减去当次输入预扣（幂等尽力而为；归还到负数会被钳回 0）。
    /// </summary>
    Task ReleaseAsync(long userId, string modelKey, int inputTokens, CancellationToken ct = default);

    /// <summary>成功调用的输出 token 实记（只增不判；上限不可预知，误差边界由调用方按输入预扣口径约定）。</summary>
    Task RecordOutputAsync(long userId, string modelKey, int outputTokens, CancellationToken ct = default);
}
