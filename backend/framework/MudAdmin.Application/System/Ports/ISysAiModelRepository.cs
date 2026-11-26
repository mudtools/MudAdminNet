using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// AI 模型仓储端口（sys_ai_model；对应源端 SysOssConfigMapper 的同构范式）：
/// 默认项由 <c>is_default</c> 独立列表达（不复用 status），逻辑删除由 del_flag 全局过滤器承载。
/// </summary>
public interface ISysAiModelRepository
{
    /// <summary>按主键加载</summary>
    Task<SysAiModel?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>按模型标识加载（运行期解析）</summary>
    Task<SysAiModel?> GetByKeyAsync(string modelKey, CancellationToken ct = default);

    /// <summary>取指定类型的默认模型（is_default=Y 且 status=0）</summary>
    Task<SysAiModel?> GetDefaultAsync(string modelType, CancellationToken ct = default);

    /// <summary>列出全部启用的 Chat 模型（Embedding/Rerank 不进入对话模型列表）</summary>
    Task<IReadOnlyList<SysAiModel>> ListEnabledAsync(CancellationToken ct = default);

    /// <summary>模型标识唯一性校验（排除 excludeId）</summary>
    Task<bool> ExistsByKeyAsync(string modelKey, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增模型（雪花主键由持久化 AOP 回填）</summary>
    Task AddAsync(SysAiModel entity, CancellationToken ct = default);

    /// <summary>
    /// 修改模型（0 行受影响表示目标不存在）。
    /// 必须走实体更新路径：<c>[EncryptField]</c> 的加密挂在 Aop.AuditValue 上，逐列 <c>Set(列, 值)</c> 不会触发加密。
    /// </summary>
    Task<bool> UpdateAsync(SysAiModel entity, CancellationToken ct = default);

    /// <summary>把指定类型的全部模型默认标记置为指定值（设默认前先清零，保证同类型唯一）</summary>
    Task<int> SetAllDefaultAsync(string modelType, bool isDefault, CancellationToken ct = default);

    /// <summary>
    /// 清除指向这些模型标识的降级配置（模型被删除/改名时调用，避免留下永远解析不到的悬空降级链）
    /// </summary>
    Task<int> ClearFallbackReferencesAsync(IReadOnlyCollection<string> modelKeys, CancellationToken ct = default);

    /// <summary>批量逻辑删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
