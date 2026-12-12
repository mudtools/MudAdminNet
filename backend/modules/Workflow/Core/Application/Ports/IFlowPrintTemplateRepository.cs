using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>打印模板仓储：CRUD + 表单版本归属/名称唯一查询（并发收敛点：存活行名称唯一）</summary>
public interface IFlowPrintTemplateRepository
{
    /// <summary>按主键取存活模板</summary>
    Task<FlowPrintTemplate?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>同一表单版本下名称是否已存在（排除自身）</summary>
    Task<bool> NameExistsAsync(long formId, long formVersionId, string name, long? excludeId = null,
        CancellationToken ct = default);

    /// <summary>表单表头是否存在</summary>
    Task<bool> FormExistsAsync(long formId, CancellationToken ct = default);

    /// <summary>版本是否属于该表单</summary>
    Task<bool> FormVersionBelongsToAsync(long formId, long formVersionId, CancellationToken ct = default);

    /// <summary>新增（先清同名已删行，避免唯一索引冲突）</summary>
    Task AddAsync(FlowPrintTemplate entity, CancellationToken ct = default);

    /// <summary>更新（条件更新，返回是否命中存活行）</summary>
    Task<bool> UpdateAsync(FlowPrintTemplate entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    /// <summary>按单据 id 读取表单数据（flow_form_data，含逻辑删除过滤）</summary>
    Task<FlowFormData?> GetFormDataAsync(long dataId, CancellationToken ct = default);
}
