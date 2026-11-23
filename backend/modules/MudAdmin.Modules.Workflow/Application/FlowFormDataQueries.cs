using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 单据读侧：列表/详情/统计；写入面在发起与办理命令内闭环（R2-02），不属于查询职责。

/// <summary>单据分页（GET /workflow/form/{id}/data/list；表单 + 数据权限 + 状态派生筛选）</summary>
public sealed record GetFlowFormDataPageQuery(long FormId, PageQuery Page, FlowFormDataQueryBo Query)
    : IQuery<PageResult<FlowFormDataVo>>;

/// <summary>单据详情（GET /workflow/form/data/{dataId}；数据范围 + 实例参与人双重校验）</summary>
public sealed record GetFlowFormDataDetailQuery(long Id) : IQuery<FlowFormDataDetailVo>;

/// <summary>单据统计（GET /workflow/form/data/statistics；formId 为空时统计全部可见单据）</summary>
public sealed record GetFlowFormDataStatisticsQuery(long? FormId) : IQuery<FlowFormDataStatisticsVo>;

/// <summary>单据导出（POST /workflow/form/{id}/data/export；筛选与数据权限同分页，超上限直接拒绝）</summary>
public sealed record GetFlowFormDataExportQuery(long FormId, FlowFormDataQueryBo Query)
    : IQuery<FlowFormDataExportVo>;
