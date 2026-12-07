using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 提示词版本历史仓储（追加写入；不做更新与删除）。与主表同事务写入，保证「正文变了但历史没记」不会发生。
/// </summary>
public interface ISysAiPromptVersionRepository
{
    /// <summary>追加一条历史（写入时点的主表正文快照）。</summary>
    Task AddAsync(SysAiPromptVersion entity, CancellationToken ct = default);

    /// <summary>按版本倒序列出某提示词的全部历史。</summary>
    Task<IReadOnlyList<SysAiPromptVersion>> ListAsync(long promptId, CancellationToken ct = default);

    /// <summary>取指定版本的历史正文（回滚来源）。</summary>
    Task<SysAiPromptVersion?> GetAsync(long promptId, int version, CancellationToken ct = default);

    /// <summary>是否已有任何历史行（用于首次改版时补齐旧版的唯一一次自愈）。</summary>
    Task<bool> ExistsAnyAsync(long promptId, CancellationToken ct = default);
}
