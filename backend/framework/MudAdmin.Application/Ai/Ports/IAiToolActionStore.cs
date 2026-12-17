using MudAdmin.Domain.System;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 待确认工具动作的创建参数：<paramref name="PayloadJson"/> 为动作参数（如文档草稿内容），
/// 只由用户确认端点反序列化执行，AI 适配器<b>不</b>直接落业务数据。
/// </summary>
public sealed record AiToolActionCreate(
    string SessionId,
    long UserId,
    string ToolKey,
    string PayloadJson,
    DateTime ExpireTime);

/// <summary>待确认工具动作（读取侧；所有查询以 <c>user_id + id</c> 为前置条件）。</summary>
public sealed record AiToolActionRecord(
    long Id,
    string SessionId,
    long UserId,
    string ToolKey,
    string PayloadJson,
    string Status,
    DateTime ExpireTime,
    DateTime CreateTime);

/// <summary>
/// AI 工具动作存储（docs/需求说明-05-AI.md）：
/// 承载“提议 + 确认”两阶段写工具的待确认提案。
/// <para>
/// 实现位于 Persistence.FreeSql；AI 适配器只依赖本端口，不直接使用 FreeSql。
/// 状态迁移用条件更新（CAS）保证“同一提案只会被执行一次”。
/// </para>
/// </summary>
public interface IAiToolActionStore
{
    /// <summary>写入一条 Pending 提案，返回提案主键</summary>
    Task<long> CreateAsync(AiToolActionCreate create, CancellationToken ct = default);

    /// <summary>按「归属用户 + 主键」读取；不存在或越权均返回 null</summary>
    Task<AiToolActionRecord?> FindAsync(long id, long userId, CancellationToken ct = default);

    /// <summary>
    /// 条件确认：仅当状态为 Pending 且未过期时置为 Confirmed 并返回 true；
    /// 同时把同一条已过期提案惰性标记为 Expired。
    /// </summary>
    Task<bool> TryConfirmAsync(long id, long userId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>条件取消：仅当状态为 Pending 且未过期时置为 Cancelled 并返回 true。</summary>
    Task<bool> TryCancelAsync(long id, long userId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>确认执行失败时回退为 Pending，允许用户在有效期内重试</summary>
    Task<bool> RevertToPendingAsync(long id, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>按「归属用户 + 会话」列出提案（审计轨迹用；时间正序，最多 limit 条）；不存在/越权返回空</summary>
    Task<IReadOnlyList<AiToolActionRecord>> ListBySessionAsync(long userId, string sessionId, int limit,
        CancellationToken ct = default);

    /// <summary>把已过期的 Pending 提案标记为 Expired，返回处理条数（供惰性/批量清理调用）</summary>
    Task<int> ExpireAsync(DateTime nowUtc, int batchSize, CancellationToken ct = default);
}

/// <summary>状态常量转发（持久化与命令层共用同一口径，避免字符串漂移）</summary>
public static class AiToolActionStatus
{
    /// <summary>待确认</summary>
    public const string Pending = SysAiToolAction.StatusPending;

    /// <summary>已确认</summary>
    public const string Confirmed = SysAiToolAction.StatusConfirmed;

    /// <summary>已取消</summary>
    public const string Cancelled = SysAiToolAction.StatusCancelled;

    /// <summary>已过期</summary>
    public const string Expired = SysAiToolAction.StatusExpired;
}
