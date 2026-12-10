using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 模型模板预设仓储端口（<c>sys_ai_provider_model_preset</c>）：
/// 同供应商内模型名唯一（含逻辑删除墓碑），供模型页「从模板快速填充」目录与安装种子补种使用。
/// </summary>
public interface ISysAiProviderModelPresetRepository
{
    /// <summary>按供应商 + 模型名查询（不含逻辑删除）。</summary>
    Task<SysAiProviderModelPreset?> GetAsync(string provider, string modelName, CancellationToken ct = default);

    /// <summary>同供应商内模型名是否已占用（含墓碑，防止重建同名模板）。</summary>
    Task<bool> ExistsAsync(string provider, string modelName, CancellationToken ct = default);

    /// <summary>全部启用模板（按 Sort 升序，供目录端点与种子对账）。</summary>
    Task<IReadOnlyList<SysAiProviderModelPreset>> ListEnabledAsync(CancellationToken ct = default);

    Task AddAsync(SysAiProviderModelPreset entity, CancellationToken ct = default);
}
