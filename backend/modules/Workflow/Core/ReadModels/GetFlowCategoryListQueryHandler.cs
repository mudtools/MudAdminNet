using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>流程分类列表 Handler（源 queryList：扁平列表，不分页）</summary>
public sealed class GetFlowCategoryListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowCategoryListQuery, IReadOnlyList<FlowCategoryVo>>
{
    public async ValueTask<IReadOnlyList<FlowCategoryVo>> Handle(GetFlowCategoryListQuery query, CancellationToken cancellationToken)
        => await FlowCategoryProjection.LoadAsync(fsql, query.CategoryId, query.ParentId, query.CategoryName,
            query.Keyword, cancellationToken);
}
