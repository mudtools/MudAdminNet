using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>表单分类树 Handler：扁平分类按 parent_id 组树（父节点不在结果集时作根）</summary>
public sealed class GetFlowFormCategoryTreeQueryHandler(IFlowFormCategoryRepository repository)
    : IQueryHandler<GetFlowFormCategoryTreeQuery, IReadOnlyList<FlowCategoryTreeVo>>
{
    public async ValueTask<IReadOnlyList<FlowCategoryTreeVo>> Handle(GetFlowFormCategoryTreeQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await repository.GetAllAsync(cancellationToken);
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
