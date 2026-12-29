using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程分类树 Handler（源 selectCategoryTreeList → TreeBuildUtils.buildMultiRoot）：
/// 父节点不在筛选结果集中的节点作为根，逐层挂载 children。
/// </summary>
public sealed class GetFlowCategoryTreeQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowCategoryTreeQuery, IReadOnlyList<FlowCategoryTreeVo>>
{
    public async ValueTask<IReadOnlyList<FlowCategoryTreeVo>> Handle(GetFlowCategoryTreeQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await FlowCategoryProjection
            .Build(fsql, query.CategoryId, query.ParentId, query.CategoryName)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var nodes = rows.Select(row => new FlowCategoryTreeVo
        {
            Id = row.CategoryId,
            ParentId = row.ParentId,
            Label = row.CategoryName,
            Weight = row.OrderNum
        }).ToList();

        var byId = nodes.ToDictionary(node => node.Id);
        var roots = new List<FlowCategoryTreeVo>();
        foreach (var node in nodes)
        {
            if (byId.TryGetValue(node.ParentId, out var parent) && !ReferenceEquals(parent, node))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }
        return roots;
    }
}
