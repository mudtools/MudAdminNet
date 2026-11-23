using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程表单仓储端口（对应源 warm-flow <c>FlowFormDao</c> / <c>FormServiceImpl</c>）：
/// 表单库分页与写侧、设计器"已发布表单"下拉、表单内容读写、任务表单加载，以及删除/失效前的引用检查。
/// </summary>
public interface IFlowFormRepository
{
    /// <summary>按主键加载表单（逻辑删除排除）</summary>
    Task<FlowForm?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>已发布在线表单（is_publish=1 且 form_type=0，按主键升序；供在线表单下拉/发起，外挂表单不参与）</summary>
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

    /// <summary>批量删除草稿（物理删除；已发布/已失效不参与）</summary>
    Task<int> DeleteDraftsAsync(long[] ids, CancellationToken ct = default);

    /// <summary>是否被已发布/已失效的流程定义或节点引用</summary>
    Task<bool> HasPublishedReferenceAsync(long formId, CancellationToken ct = default);

    /// <summary>是否已被流程实例使用</summary>
    Task<bool> HasInstanceReferenceAsync(long formId, CancellationToken ct = default);

    /// <summary>表单引用明细（定义级/节点级绑定 + 实例数；删除/失效清单与 Has* 共用同一口径）</summary>
    Task<FlowFormReferenceInfo> GetReferencesAsync(long formId, CancellationToken ct = default);

    /// <summary>批量统计每个表单被多少个活定义引用（列表"引用数"列）</summary>
    Task<IReadOnlyDictionary<long, int>> CountReferencesAsync(IReadOnlyCollection<long> formIds,
        CancellationToken ct = default);
}

/// <summary>单个表单的引用明细</summary>
public sealed record FlowFormReferenceInfo(
    IReadOnlyList<FlowFormReferenceDefinition> Definitions,
    int InstanceCount)
{
    public bool HasPublishedReference => Definitions.Any(definition =>
        definition.IsPublish is WorkflowPublishStatus.Published or WorkflowPublishStatus.Expired);

    public bool HasInstanceReference => InstanceCount > 0;
}

/// <summary>引用该表单的流程定义（NodeCodes 非空表示来自节点级绑定）</summary>
public sealed record FlowFormReferenceDefinition(
    long DefinitionId,
    string? FlowCode,
    string? FlowName,
    string? Version,
    int IsPublish,
    IReadOnlyList<string> NodeCodes);
