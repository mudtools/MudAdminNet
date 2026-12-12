using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>流程发起继承：定义 → 自身 + 所属分类及其祖先分类（批量查询，无 N+1）。</summary>
public sealed class WorkflowStartScopeInheritanceResolver(IFreeSql fsql) : IResourceGrantInheritanceResolver
{
    public string ResourceType => WorkflowResourceAccess.DefinitionType;

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<ResourceGrantTarget>>> ResolveTargetsAsync(
        IReadOnlyCollection<long> resourceIds, CancellationToken ct = default)
    {
        var ids = resourceIds.Distinct().ToArray();
        var result = new Dictionary<long, IReadOnlyList<ResourceGrantTarget>>(ids.Length);
        if (ids.Length == 0)
        {
            return result;
        }

        var definitions = await fsql.Select<FlowDefinition>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Category }, ct);
        var categories = await fsql.Select<FlowCategory>()
            .ToListAsync(a => new { a.CategoryId, a.Ancestors }, ct);
        var categoryMap = categories.ToDictionary(a => a.CategoryId);
        var definitionMap = definitions.ToDictionary(a => a.Id);

        foreach (var id in ids)
        {
            var targets = new List<ResourceGrantTarget>
            {
                new(WorkflowResourceAccess.DefinitionType, id)
            };
            if (definitionMap.TryGetValue(id, out var definition)
                && long.TryParse(definition.Category, out var categoryId)
                && categoryMap.TryGetValue(categoryId, out var category))
            {
                var categoryIds = new List<long> { categoryId };
                categoryIds.AddRange(FlowCategory.ParseAncestors(category.Ancestors));
                targets.AddRange(categoryIds.Distinct().Where(a => a > 0)
                    .Select(a => new ResourceGrantTarget(WorkflowResourceAccess.CategoryType, a)));
            }
            result[id] = targets;
        }
        return result;
    }
}
