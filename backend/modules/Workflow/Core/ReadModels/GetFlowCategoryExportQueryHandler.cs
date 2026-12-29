using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>流程分类导出 Handler（源 export：复用列表筛选条件，导出 Excel 列见 FlowCategoryVo 标注）</summary>
public sealed class GetFlowCategoryExportQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowCategoryExportQuery, IReadOnlyList<FlowCategoryVo>>
{
    public async ValueTask<IReadOnlyList<FlowCategoryVo>> Handle(GetFlowCategoryExportQuery query, CancellationToken cancellationToken)
        => await FlowCategoryProjection.LoadAsync(fsql, query.CategoryId, query.ParentId, query.CategoryName,
            query.Keyword, cancellationToken);
}
