using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>发起范围仓储；分类祖先按精确 ID 展开，写操作使用当前命令事务。</summary>
public sealed class FlowStartScopeRepository(IFreeSql fsql) : IFlowStartScopeRepository
{
    public async Task<IReadOnlyList<FlowStartScope>> GetDirectAsync(int targetType, long targetId,
        CancellationToken ct = default)
        => await fsql.Select<FlowStartScope>()
            .Where(a => a.TargetType == targetType && a.TargetId == targetId)
            .OrderBy(a => a.SubjectType)
            .OrderBy(a => a.SubjectId)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowStartScopeRow>> GetEffectiveForDefinitionsAsync(
        IReadOnlyCollection<long> definitionIds, CancellationToken ct = default)
    {
        var ids = definitionIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var definitions = await fsql.Select<FlowDefinition>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Category }, ct);
        if (definitions.Count == 0)
        {
            return [];
        }

        var categories = await fsql.Select<FlowCategory>()
            .ToListAsync(a => new { a.CategoryId, a.Ancestors, a.CategoryName }, ct);
        var categoryMap = categories.ToDictionary(a => a.CategoryId);
        var definitionCategories = new Dictionary<long, long[]>();
        var allCategoryIds = new HashSet<long>();
        foreach (var definition in definitions)
        {
            var categoryIds = new List<long>();
            if (long.TryParse(definition.Category, out var categoryId) &&
                categoryMap.TryGetValue(categoryId, out var category))
            {
                categoryIds.Add(categoryId);
                categoryIds.AddRange(FlowCategory.ParseAncestors(category.Ancestors));
            }
            var distinct = categoryIds.Distinct().ToArray();
            definitionCategories[definition.Id] = distinct;
            foreach (var id in distinct)
            {
                allCategoryIds.Add(id);
            }
        }

        var direct = await fsql.Select<FlowStartScope>()
            .Where(a => a.TargetType == FlowStartScopeTarget.Definition && ids.Contains(a.TargetId))
            .ToListAsync(ct);
        var categoryRows = allCategoryIds.Count == 0
            ? []
            : await fsql.Select<FlowStartScope>()
                .Where(a => a.TargetType == FlowStartScopeTarget.Category && allCategoryIds.Contains(a.TargetId))
                .ToListAsync(ct);

        var rows = new List<FlowStartScopeRow>();
        foreach (var definition in definitions)
        {
            foreach (var scope in direct.Where(a => a.TargetId == definition.Id))
            {
                rows.Add(new FlowStartScopeRow(definition.Id, null, null, scope.SubjectType, scope.SubjectId));
            }
            var categoryIds = definitionCategories[definition.Id].ToHashSet();
            foreach (var scope in categoryRows.Where(a => categoryIds.Contains(a.TargetId)))
            {
                rows.Add(new FlowStartScopeRow(definition.Id, scope.TargetId,
                    categoryMap[scope.TargetId].CategoryName, scope.SubjectType, scope.SubjectId));
            }
        }
        return rows;
    }

    public async Task AcquireTargetLockAsync(int targetType, long targetId, CancellationToken ct = default)
    {
        await fsql.InsertOrUpdate<FlowStartScopeLock>()
            .SetSource(new FlowStartScopeLock { TargetType = targetType, TargetId = targetId })
            .IfExistsDoNothing()
            .ExecuteAffrowsAsync(ct);
        await fsql.Select<FlowStartScopeLock>()
            .Where(a => a.TargetType == targetType && a.TargetId == targetId)
            .ForUpdate()
            .FirstAsync(ct);
    }

    public async Task ReplaceAsync(int targetType, long targetId, IReadOnlyList<FlowStartScope> scopes,
        CancellationToken ct = default)
    {
        await AcquireTargetLockAsync(targetType, targetId, ct);
        await DeleteDirectAsync(targetType, targetId, ct);
        if (scopes.Count > 0)
        {
            await fsql.Insert<FlowStartScope>(scopes).ExecuteAffrowsAsync(ct);
        }
    }

    public async Task DeleteByDefinitionsAsync(IReadOnlyCollection<long> definitionIds,
        CancellationToken ct = default)
    {
        var ids = definitionIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }
        await AcquireTargetLocksAsync(FlowStartScopeTarget.Definition, ids, ct);
        await fsql.Delete<FlowStartScope>()
            .Where(a => a.TargetType == FlowStartScopeTarget.Definition && ids.Contains(a.TargetId))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task DeleteByCategoryAsync(long categoryId, CancellationToken ct = default)
    {
        await AcquireTargetLockAsync(FlowStartScopeTarget.Category, categoryId, ct);
        await DeleteDirectAsync(FlowStartScopeTarget.Category, categoryId, ct);
    }

    public async Task CopyForDefinitionAsync(long sourceDefinitionId, long targetDefinitionId,
        CancellationToken ct = default)
    {
        var targetIds = new[] { sourceDefinitionId, targetDefinitionId }.Distinct().OrderBy(id => id).ToArray();
        await AcquireTargetLocksAsync(FlowStartScopeTarget.Definition, targetIds, ct);
        var source = await GetDirectAsync(FlowStartScopeTarget.Definition, sourceDefinitionId, ct);
        await DeleteDirectAsync(FlowStartScopeTarget.Definition, targetDefinitionId, ct);
        if (source.Count == 0)
        {
            return;
        }
        var copies = source.Select(item => new FlowStartScope
        {
            TargetType = FlowStartScopeTarget.Definition,
            TargetId = targetDefinitionId,
            SubjectType = item.SubjectType,
            SubjectId = item.SubjectId
        }).ToList();
        await fsql.Insert<FlowStartScope>(copies).ExecuteAffrowsAsync(ct);
    }

    private Task<int> DeleteDirectAsync(int targetType, long targetId, CancellationToken ct)
        => fsql.Delete<FlowStartScope>()
            .Where(a => a.TargetType == targetType && a.TargetId == targetId)
            .ExecuteAffrowsAsync(ct);

    private async Task AcquireTargetLocksAsync(int targetType, IReadOnlyCollection<long> targetIds,
        CancellationToken ct)
    {
        foreach (var targetId in targetIds.OrderBy(id => id))
        {
            await AcquireTargetLockAsync(targetType, targetId, ct);
        }
    }
}
