using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>流程分类详情 Handler（源 queryById → selectVoById）</summary>
public sealed class GetFlowCategoryQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowCategoryQuery, FlowCategoryVo?>
{
    public async ValueTask<FlowCategoryVo?> Handle(GetFlowCategoryQuery query, CancellationToken cancellationToken)
    {
        var row = await fsql.Select<FlowCategory>()
            .Where(a => a.CategoryId == query.CategoryId)
            .FirstAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var names = await FlowCategoryProjection.LoadNameMapAsync(fsql, cancellationToken);
        return FlowCategoryProjection.Map(row, names);
    }
}
