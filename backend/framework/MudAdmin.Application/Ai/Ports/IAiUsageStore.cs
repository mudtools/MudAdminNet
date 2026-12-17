using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 一次对话的用量快照（docs/需求说明-05-AI.md）：
/// 由对话链路在收尾时汇总后交 <see cref="IAiUsageStore"/> 落库。
/// <para>
/// <see cref="ModelKey"/> 是<b>实际服务</b>的模型（降级后即被降级到的模型），
/// 与"每用户每日配额"计数口径一致；<see cref="DegradedFrom"/> 记录主模型，便于定位上游故障。
/// </para>
/// </summary>
public sealed record AiUsageEntry(
    long UserId,
    /// <summary>调用发生时的用户部门快照（后台任务为 null）</summary>
    long? DeptId,
    string ModelKey,
    string? ModelName,
    string? SessionId,
    string? DegradedFrom,
    int InputTokens,
    int OutputTokens,
    int DurationMs,
    bool Success,
    bool Stream,
    /// <summary>显式主键（父子轮归因需要父行先有 id）；0 表示由雪花生成</summary>
    long Id = 0,
    /// <summary>父轮用量行标识（子智能体调用时指向父行；顶层请求为 null）</summary>
    long? ParentTurnId = null,
    /// <summary>实际发起本次调用的子智能体标识（顶层请求为 null）</summary>
    long? SubAgentId = null,
    /// <summary>引用链深度（顶层为 0，每下钻一层 +1）</summary>
    int Depth = 0,
    /// <summary>场景标识（<see cref="AiUsageScenes"/>）；空值按对话处理，兼容历史行</summary>
    string? Scene = null);

/// <summary>
/// AI 用量仓储端口（sys_ai_usage）：
/// 写入必须"尽力而为"（失败只告警，绝不影响已经生成的回复），读取用于配额判定与运营看板。
/// </summary>
public interface IAiUsageStore
{
    /// <summary>追加一行用量记录</summary>
    Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default);

    /// <summary>
    /// 指定用户今日（展示时区日界）对指定模型的<b>成功</b>调用次数，用于 Redis 不可用时的配额兜底。
    /// 失败调用的 Redis 预扣已由调用方归还，因此这里不统计失败行，避免"失败越多次配额越紧"。
    /// 配额为 0（不限）时调用方不应查询。
    /// </summary>
    Task<int> CountTodayAsync(long userId, string modelKey, CancellationToken ct = default);

    /// <summary>
    /// 指定用户今日对指定模型的成功行 token 合计（输入 + 输出），用于 Redis 不可用时的 token 配额兜底。
    /// </summary>
    Task<int> SumTodayTokensAsync(long userId, string modelKey, CancellationToken ct = default);
}
