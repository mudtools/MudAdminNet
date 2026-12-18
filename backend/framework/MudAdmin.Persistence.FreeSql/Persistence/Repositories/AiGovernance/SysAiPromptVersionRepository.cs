using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 提示词版本历史仓储：只追加与读取，不提供更新/删除（历史即证据）。
/// 唯一索引 (prompt_id, version) 兜底「同版本写两次」的编程错误。
/// </summary>
public sealed class SysAiPromptVersionRepository(IFreeSql fsql) : ISysAiPromptVersionRepository
{
    public async Task AddAsync(SysAiPromptVersion entity, CancellationToken ct = default)
        // 历史行不是聚合根，不参与领域事件登记（也从不产生事件）
        => await fsql.Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task<IReadOnlyList<SysAiPromptVersion>> ListAsync(long promptId, CancellationToken ct = default)
        => await fsql.Select<SysAiPromptVersion>().Where(a => a.PromptId == promptId)
            .OrderByDescending(a => a.Version).ToListAsync(ct);

    public async Task<SysAiPromptVersion?> GetAsync(long promptId, int version, CancellationToken ct = default)
        => await fsql.Select<SysAiPromptVersion>().Where(a => a.PromptId == promptId && a.Version == version)
            .FirstAsync(ct);

    public async Task<bool> ExistsAnyAsync(long promptId, CancellationToken ct = default)
        => await fsql.Select<SysAiPromptVersion>().Where(a => a.PromptId == promptId).AnyAsync(ct);
}
