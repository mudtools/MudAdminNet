using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程表单仓储端口（对应源 warm-flow <c>FlowFormDao</c> / <c>FormServiceImpl</c> 的读侧与内容保存）：
/// 设计器"已发布表单"下拉、表单内容读写、任务表单加载。
/// </summary>
public interface IFlowFormRepository
{
    /// <summary>按主键加载表单（逻辑删除排除）</summary>
    Task<FlowForm?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>已发布表单（is_publish=1，按主键升序；源 publishedForm）</summary>
    Task<IReadOnlyList<FlowForm>> GetPublishedAsync(CancellationToken ct = default);

    /// <summary>保存表单内容（源 saveContent 的落库部分；发布态校验在领域方法内）</summary>
    Task<bool> SaveContentAsync(long id, string? formContent, CancellationToken ct = default);
}
