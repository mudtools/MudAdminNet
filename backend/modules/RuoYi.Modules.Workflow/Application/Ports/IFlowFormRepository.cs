using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程表单仓储端口（对应源 warm-flow <c>FlowFormDao</c> / <c>FormServiceImpl</c>）：
/// 表单库分页与写侧、设计器"已发布表单"下拉、表单内容读写、任务表单加载，以及删除/失效前的引用检查。
/// </summary>
public interface IFlowFormRepository
{
    /// <summary>按主键加载表单（逻辑删除排除）</summary>
    Task<FlowForm?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>已发布表单（is_publish=1，按主键升序；源 publishedForm）</summary>
    Task<IReadOnlyList<FlowForm>> GetPublishedAsync(CancellationToken ct = default);

    /// <summary>同一表单编码的全部版本（版本号递增依据）</summary>
    Task<IReadOnlyList<FlowForm>> GetVersionsAsync(string formCode, CancellationToken ct = default);

    /// <summary>表单库分页（名称/编码模糊、类型/状态过滤，排序走 OrderByMapper 白名单）</summary>
    Task<(int Total, IReadOnlyList<FlowForm> Rows)> GetPageAsync(FlowFormQueryBo query, PageQuery page,
        CancellationToken ct = default);

    /// <summary>同一编码+版本是否已存在（排除指定主键）</summary>
    Task<bool> FormCodeExistsAsync(string formCode, string version, long? excludeId, CancellationToken ct = default);

    /// <summary>新增表单（主键由持久化层雪花算法回填）</summary>
    Task AddAsync(FlowForm form, CancellationToken ct = default);

    /// <summary>更新草稿基础信息（名称/类型/路径/扩展）</summary>
    Task<bool> UpdateAsync(FlowForm form, CancellationToken ct = default);

    /// <summary>保存表单内容（源 saveContent 的落库部分；发布态校验在领域方法内）</summary>
    Task<bool> SaveContentAsync(long id, string? formContent, CancellationToken ct = default);

    /// <summary>更新发布状态（0未发布 1已发布 9失效）</summary>
    Task<bool> UpdatePublishStateAsync(long id, int state, CancellationToken ct = default);

    /// <summary>批量逻辑删除（仅草稿；已发布/已失效不参与）</summary>
    Task<int> DeleteDraftsAsync(long[] ids, CancellationToken ct = default);

    /// <summary>是否被已发布/已失效的流程定义或节点引用</summary>
    Task<bool> HasPublishedReferenceAsync(long formId, CancellationToken ct = default);

    /// <summary>是否已被流程实例使用</summary>
    Task<bool> HasInstanceReferenceAsync(long formId, CancellationToken ct = default);
}
