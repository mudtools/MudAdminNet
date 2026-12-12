using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>查询流程定义的直接授权与分类继承（只读）。</summary>
public sealed record GetFlowDefinitionGrantsQuery(long DefinitionId) : IQuery<ResourceGrantConfigVo>;

/// <summary>查询流程分类的直接授权。</summary>
public sealed record GetFlowCategoryGrantsQuery(long CategoryId) : IQuery<ResourceGrantConfigVo>;

public sealed class GetFlowDefinitionGrantsQueryHandler(
    IFreeSql fsql,
    IResourceGrantService grants,
    WorkflowStartScopeInheritanceResolver inheritance,
    IFlowDefinitionRepository definitions)
    : IQueryHandler<GetFlowDefinitionGrantsQuery, ResourceGrantConfigVo>
{
    public async ValueTask<ResourceGrantConfigVo> Handle(GetFlowDefinitionGrantsQuery query,
        CancellationToken cancellationToken)
    {
        if (await definitions.GetAsync(query.DefinitionId, cancellationToken) is null)
        {
            throw new DomainException("流程定义不存在或已删除");
        }

        var items = await grants.ListAsync(WorkflowResourceAccess.DefinitionType, query.DefinitionId,
            cancellationToken);
        var targets = await inheritance.ResolveTargetsAsync([query.DefinitionId], cancellationToken);
        var categoryIds = targets.TryGetValue(query.DefinitionId, out var resolved)
            ? resolved.Where(a => a.ResourceType == WorkflowResourceAccess.CategoryType)
                .Select(a => a.ResourceId).Distinct().OrderBy(a => a).ToArray()
            : [];
        var names = categoryIds.Length == 0
            ? new Dictionary<long, string?>()
            : (await fsql.Select<FlowCategory>()
                .Where(a => categoryIds.Contains(a.CategoryId))
                .ToListAsync(a => new { a.CategoryId, a.CategoryName }, cancellationToken))
                .ToDictionary(a => a.CategoryId, a => (string?)a.CategoryName);

        var inherited = new List<ResourceGrantInheritedGroupVo>(categoryIds.Length);
        foreach (var categoryId in categoryIds)
        {
            var categoryItems = await grants.ListAsync(WorkflowResourceAccess.CategoryType, categoryId,
                cancellationToken);
            if (categoryItems.Count == 0)
            {
                continue;
            }
            inherited.Add(new ResourceGrantInheritedGroupVo
            {
                GroupId = categoryId,
                GroupName = names.GetValueOrDefault(categoryId),
                Items = [.. categoryItems.Select(Map)]
            });
        }

        return new ResourceGrantConfigVo
        {
            ResourceType = WorkflowResourceAccess.DefinitionType,
            ResourceId = query.DefinitionId,
            Version = 0,
            Items = [.. items.Select(Map)],
            Inherited = inherited
        };
    }

    private static ResourceGrantItemVo Map(ResourceGrantItem item) => new()
    {
        SubjectType = item.SubjectType,
        SubjectId = item.SubjectId,
        Actions = item.Actions
    };
}

public sealed class GetFlowCategoryGrantsQueryHandler(
    IResourceGrantService grants,
    IFlowCategoryRepository categories)
    : IQueryHandler<GetFlowCategoryGrantsQuery, ResourceGrantConfigVo>
{
    public async ValueTask<ResourceGrantConfigVo> Handle(GetFlowCategoryGrantsQuery query,
        CancellationToken cancellationToken)
    {
        if (await categories.GetAsync(query.CategoryId, cancellationToken) is null)
        {
            throw new DomainException("流程分类不存在或已删除");
        }
        var items = await grants.ListAsync(WorkflowResourceAccess.CategoryType, query.CategoryId,
            cancellationToken);
        return new ResourceGrantConfigVo
        {
            ResourceType = WorkflowResourceAccess.CategoryType,
            ResourceId = query.CategoryId,
            Version = 0,
            Items =
            [
                .. items.Select(a => new ResourceGrantItemVo
                {
                    SubjectType = a.SubjectType,
                    SubjectId = a.SubjectId,
                    Actions = a.Actions
                })
            ]
        };
    }
}
