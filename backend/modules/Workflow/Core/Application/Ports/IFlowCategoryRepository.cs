using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程分类仓储端口。
/// 约定：流程分类是全局主数据（源端无 @DataPermission），读写均不叠加数据权限；
/// 祖先链精确匹配与后代级联更新由实现负责。
/// </summary>
public interface IFlowCategoryRepository
{
    /// <summary>按主键加载（逻辑删除行由全局过滤器排除）</summary>
    Task<FlowCategory?> GetAsync(long categoryId, CancellationToken ct = default);

    /// <summary>按条件查询扁平列表（源 buildQueryWrapper：categoryId/parentId 等值 + categoryName 模糊）</summary>
    Task<IReadOnlyList<FlowCategory>> GetListAsync(long? categoryId, long? parentId, string? categoryName,
        CancellationToken ct = default);

    /// <summary>全量未删除列表（批量导入规划用，按父级与排序稳定输出）</summary>
    Task<IReadOnlyList<FlowCategory>> ListAsync(CancellationToken ct = default);

    /// <summary>查询全部后代分类（祖先链包含 categoryId 的所有层级）</summary>
    Task<IReadOnlyList<FlowCategory>> GetDescendantsAsync(long categoryId, CancellationToken ct = default);

    /// <summary>同父级下名称是否已存在（源 checkCategoryNameUnique：categoryName + parentId）</summary>
    Task<bool> ExistsByNameAsync(string categoryName, long parentId, long? excludeId = null,
        CancellationToken ct = default);

    /// <summary>是否存在下级分类（源 hasChildByCategoryId）</summary>
    Task<bool> ExistsChildAsync(long categoryId, CancellationToken ct = default);

    /// <summary>分类下是否已绑定流程定义（源 checkCategoryExistDefinition → flow_definition.category）</summary>
    Task<bool> ExistsDefinitionAsync(long categoryId, CancellationToken ct = default);

    /// <summary>新增分类</summary>
    Task AddAsync(FlowCategory entity, CancellationToken ct = default);

    /// <summary>修改分类（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateAsync(FlowCategory entity, CancellationToken ct = default);

    /// <summary>逻辑删除分类</summary>
    Task<int> DeleteAsync(long categoryId, CancellationToken ct = default);

    /// <summary>清理同父同名的已删除行（批量导入避免唯一名冲突）</summary>
    Task<int> PurgeDeletedAsync(long parentId, string categoryName, CancellationToken ct = default);
}
