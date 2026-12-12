using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 表单分类仓储端口：表单库左侧树与设计器/发起页分组共用。
/// 分类为全局主数据，不叠加数据权限；删除前由用例校验下级与表单占用。
/// </summary>
public interface IFlowFormCategoryRepository
{
    /// <summary>按主键加载（逻辑删除行排除）</summary>
    Task<FlowFormCategory?> GetAsync(long categoryId, CancellationToken ct = default);

    /// <summary>全部分类（按祖级链/排序返回扁平列表，供组树）</summary>
    Task<IReadOnlyList<FlowFormCategory>> GetAllAsync(CancellationToken ct = default);

    /// <summary>查询全部后代分类</summary>
    Task<IReadOnlyList<FlowFormCategory>> GetDescendantsAsync(long categoryId, CancellationToken ct = default);

    /// <summary>同父级下名称是否已存在</summary>
    Task<bool> ExistsByNameAsync(string categoryName, long parentId, long? excludeId = null,
        CancellationToken ct = default);

    /// <summary>是否存在下级分类</summary>
    Task<bool> ExistsChildAsync(long categoryId, CancellationToken ct = default);

    /// <summary>分类下是否已有表单</summary>
    Task<bool> ExistsFormAsync(long categoryId, CancellationToken ct = default);

    /// <summary>新增分类</summary>
    Task AddAsync(FlowFormCategory entity, CancellationToken ct = default);

    /// <summary>修改分类（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateAsync(FlowFormCategory entity, CancellationToken ct = default);

    /// <summary>逻辑删除分类</summary>
    Task<int> DeleteAsync(long categoryId, CancellationToken ct = default);
}
