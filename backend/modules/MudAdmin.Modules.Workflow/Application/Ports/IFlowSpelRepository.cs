using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>流程 SpEL 表达式仓储端口（对应源 FlwSpelMapper）</summary>
public interface IFlowSpelRepository
{
    /// <summary>按主键加载（逻辑删除行由全局过滤器排除）</summary>
    Task<FlowSpel?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>预览表达式是否已存在（源 validEntityBeforeSave 的唯一性校验）</summary>
    Task<bool> ExistsViewSpelAsync(string viewSpel, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增表达式</summary>
    Task AddAsync(FlowSpel entity, CancellationToken ct = default);

    /// <summary>修改表达式（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateAsync(FlowSpel entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除表达式</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
