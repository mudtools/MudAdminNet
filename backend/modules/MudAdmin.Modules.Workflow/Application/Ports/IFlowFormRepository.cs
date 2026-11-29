using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程表单仓储端口（对应源 warm-flow <c>FlowFormDao</c> / <c>FormServiceImpl</c>）：
/// 一表一义之后表头（flow_form）与版本（flow_form_version）分离，
/// 读侧统一提供"表头 + 工作版本"（草稿优先，其次当前发布版本），运行时按实例固化的 form_version_id 渲染。
/// </summary>
public interface IFlowFormRepository
{
    /// <summary>按主键加载表单表头（逻辑删除排除）</summary>
    Task<FlowForm?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>事务内锁定表单表头，串行化草稿版本创建与发布</summary>
    Task<FlowForm?> GetForUpdateAsync(long id, CancellationToken ct = default);

    /// <summary>按主键加载版本行</summary>
    Task<FlowFormVersionRecord?> GetVersionAsync(long versionId, CancellationToken ct = default);

    /// <summary>表头的全部版本（按版本号升序）</summary>
    Task<IReadOnlyList<FlowFormVersionRecord>> GetVersionsAsync(long formId, CancellationToken ct = default);

    /// <summary>当前发布版本（表头 current_version_id；草稿/失效时仍保留最后发布版本供历史渲染）</summary>
    Task<FlowFormVersionRecord?> GetCurrentVersionAsync(FlowForm form, CancellationToken ct = default);

    /// <summary>工作版本：存在草稿版本时取最新草稿，否则取当前发布版本（设计器/编辑口径）</summary>
    Task<FlowFormVersionRecord?> GetWorkingVersionAsync(long formId, CancellationToken ct = default);

    /// <summary>批量工作版本（表单库列表，避免逐行查询）</summary>
    Task<IReadOnlyDictionary<long, FlowFormVersionRecord>> GetWorkingVersionMapAsync(
        IReadOnlyCollection<long> formIds, CancellationToken ct = default);

    /// <summary>批量按 id 取版本行（单据按固化版本渲染）</summary>
    Task<IReadOnlyDictionary<long, FlowFormVersionRecord>> GetVersionMapAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default);

    /// <summary>已发布的内置表单（表头 + 发布态，按主键升序；业务表单只做登记，不进在线表单链路）</summary>
    Task<IReadOnlyList<FlowForm>> GetPublishedAsync(CancellationToken ct = default);

    /// <summary>表单库分页（名称/编码模糊、类型/状态过滤，排序走 OrderByMapper 白名单）</summary>
    Task<(int Total, IReadOnlyList<FlowForm> Rows)> GetPageAsync(FlowFormQueryBo query, PageQuery page,
        CancellationToken ct = default);

    /// <summary>表单编码是否已存在（排除指定主键）</summary>
    Task<bool> FormCodeExistsAsync(string formCode, long? excludeId, CancellationToken ct = default);

    /// <summary>新增表单表头与初始草稿版本（主键由持久化层雪花算法回填）</summary>
    Task AddAsync(FlowForm form, FlowFormVersionRecord version, CancellationToken ct = default);

    /// <summary>新增草稿版本（复制新版本）</summary>
    Task AddVersionAsync(FlowFormVersionRecord version, CancellationToken ct = default);

    /// <summary>更新表头基础信息</summary>
    Task<bool> UpdateAsync(FlowForm form, CancellationToken ct = default);

    /// <summary>保存草稿版本结构：按加载时的草稿态与更新时间做 CAS</summary>
    Task<bool> SaveVersionContentAsync(FlowFormVersionRecord version, string? formContent,
        CancellationToken ct = default);

    /// <summary>发布版本：目标草稿与表头快照均做 CAS，成功后旧发布版本转失效</summary>
    Task<bool> PublishAsync(FlowForm form, FlowFormVersionRecord version, FlowFormPublishExpected expected,
        CancellationToken ct = default);

    /// <summary>失效表单：表头与当前发布版本同时置失效</summary>
    Task<bool> InvalidateAsync(FlowForm form, FlowFormVersionRecord? currentVersion,
        CancellationToken ct = default);

    /// <summary>批量删除草稿表单（仅从未发布的表头；版本行物理删除）</summary>
    Task<int> DeleteDraftsAsync(long[] ids, CancellationToken ct = default);

    /// <summary>删除表头下最新草稿版本（已发布表单的"删除草稿"语义）</summary>
    Task<int> DeleteDraftVersionsAsync(long formId, CancellationToken ct = default);

    /// <summary>是否被已发布/已失效的流程定义或节点引用</summary>
    Task<bool> HasPublishedReferenceAsync(long formId, CancellationToken ct = default);

    /// <summary>是否已被流程实例使用</summary>
    Task<bool> HasInstanceReferenceAsync(long formId, CancellationToken ct = default);

    /// <summary>表单引用明细（节点级绑定 + 实例数；删除/失效清单与 Has* 共用同一口径）</summary>
    Task<FlowFormReferenceInfo> GetReferencesAsync(long formId, CancellationToken ct = default);

    /// <summary>批量统计每个表单被多少个活定义引用（列表"引用数"列）</summary>
    Task<IReadOnlyDictionary<long, int>> CountReferencesAsync(IReadOnlyCollection<long> formIds,
        CancellationToken ct = default);
}

/// <summary>发布前的表头快照：用于表头 CAS，领域方法修改状态后仍保留原始期望值</summary>
public sealed record FlowFormPublishExpected(int IsPublish, long? CurrentVersionId, DateTime? UpdateTime);

/// <summary>表单表头 + 版本行的读侧组合（Version 为空表示尚无版本，理论上仅历史脏数据）</summary>
public sealed record FlowFormView(FlowForm Form, FlowFormVersionRecord? Version)
{
    /// <summary>表单结构（内置表单 rule JSON）</summary>
    public string? FormContent => Version?.FormContent;

    /// <summary>展示版本号（v1/v2/...）</summary>
    public string? VersionText => Version is null ? null : FlowFormVersion.Format(Version.Version);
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
