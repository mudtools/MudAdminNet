using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>提示词资产仓储。Key 全局唯一（含逻辑删除墓碑），更新与删除均走 Version CAS。</summary>
public interface ISysAiPromptRepository
{
    Task<SysAiPrompt?> GetAsync(long id, CancellationToken ct = default);
    Task<SysAiPrompt?> GetByKeyAsync(string promptKey, CancellationToken ct = default);
    Task<bool> ExistsByKeyAsync(string promptKey, long? excludeId = null, CancellationToken ct = default);
    Task AddAsync(SysAiPrompt entity, CancellationToken ct = default);
    Task<bool> UpdateAsync(SysAiPrompt entity, CancellationToken ct = default);
    Task<bool> DeleteAsync(SysAiPrompt entity, CancellationToken ct = default);
}
