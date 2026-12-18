using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.Persistence.ResourceAuthorization;

/// <summary>
/// 统一资源授权服务：授权行读写与主体匹配。模块写路径必须在事务内调用，并自行负责资源行锁/版本校验。
/// </summary>
public sealed class ResourceGrantService(
    IFreeSql fsql,
    IResourceAccessCatalog catalog,
    ISystemDirectory directory,
    IEnumerable<Lazy<IResourceGrantInheritanceResolver>> inheritanceResolvers) : IResourceGrantService
{
    private Dictionary<string, IResourceGrantInheritanceResolver>? _resolvers;

    // 延迟解析继承器：宿主 DI 校验/启动时不应被迫实例化模块服务（例如未配置数据库时）。
    private Dictionary<string, IResourceGrantInheritanceResolver> Resolvers =>
        _resolvers ??= inheritanceResolvers.Select(a => a.Value)
            .ToDictionary(a => a.ResourceType, StringComparer.Ordinal);

    public async Task<IReadOnlyList<ResourceGrantItem>> ListAsync(string resourceType, long resourceId,
        CancellationToken ct = default)
        => await fsql.Select<ResourceGrant>()
            .Where(a => a.ResourceType == resourceType && a.ResourceId == resourceId)
            .OrderBy(a => a.SubjectType).OrderBy(a => a.SubjectId)
            .ToListAsync(a => new ResourceGrantItem(a.SubjectType, a.SubjectId, a.Actions), ct);

    public async Task ReplaceAsync(string resourceType, long resourceId,
        IReadOnlyList<ResourceGrantItem> items, CancellationToken ct = default)
    {
        var descriptor = catalog.GetDescriptor(resourceType);
        if (resourceId <= 0)
        {
            throw new DomainException("资源标识无效");
        }

        var normalized = Normalize(descriptor, items);
        await EnsureSubjectsEnabledAsync(normalized, ct);

        await fsql.Delete<ResourceGrant>()
            .Where(a => a.ResourceType == resourceType && a.ResourceId == resourceId)
            .ExecuteAffrowsAsync(ct);
        if (normalized.Count > 0)
        {
            var rows = normalized.Select(item => new ResourceGrant
            {
                ResourceType = resourceType,
                ResourceId = resourceId,
                SubjectType = item.SubjectType,
                SubjectId = item.SubjectId,
                Actions = item.Actions
            }).ToArray();
            await fsql.Insert(rows).ExecuteAffrowsAsync(ct);
        }
    }

    public async Task DeleteAsync(string resourceType, IReadOnlyCollection<long> resourceIds,
        CancellationToken ct = default)
    {
        var ids = resourceIds.Where(a => a > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }
        await fsql.Delete<ResourceGrant>()
            .Where(a => a.ResourceType == resourceType && ids.Contains(a.ResourceId))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task CopyAsync(string resourceType, long sourceResourceId, long targetResourceId,
        CancellationToken ct = default)
    {
        if (sourceResourceId == targetResourceId)
        {
            return;
        }
        var source = await fsql.Select<ResourceGrant>()
            .Where(a => a.ResourceType == resourceType && a.ResourceId == sourceResourceId)
            .ToListAsync(ct);
        await fsql.Delete<ResourceGrant>()
            .Where(a => a.ResourceType == resourceType && a.ResourceId == targetResourceId)
            .ExecuteAffrowsAsync(ct);
        if (source.Count == 0)
        {
            return;
        }
        var copies = source.Select(item => new ResourceGrant
        {
            ResourceType = resourceType,
            ResourceId = targetResourceId,
            SubjectType = item.SubjectType,
            SubjectId = item.SubjectId,
            Actions = item.Actions
        }).ToArray();
        await fsql.Insert(copies).ExecuteAffrowsAsync(ct);
    }

    public async Task<IReadOnlyDictionary<long, ResourceGrantDecision>> EvaluateAsync(
        ResourceAccessDescriptor descriptor,
        IReadOnlyCollection<long> resourceIds,
        ResourceAccessContext context,
        long actionBit,
        CancellationToken ct = default)
    {
        var ids = resourceIds.Where(a => a > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, ResourceGrantDecision>();
        }

        var targets = await ResolveTargetsAsync(descriptor, ids, ct);
        var rows = await LoadRowsAsync(targets.Values.SelectMany(a => a).Distinct(), ct);

        var decisions = new Dictionary<long, ResourceGrantDecision>(ids.Length);
        foreach (var id in ids)
        {
            var targetList = targets.TryGetValue(id, out var resolved)
                ? resolved
                : [new ResourceGrantTarget(descriptor.ResourceType, id)];

            var configured = false;
            var mask = 0L;
            foreach (var target in targetList)
            {
                if (!rows.TryGetValue((target.ResourceType, target.ResourceId), out var targetRows))
                {
                    continue;
                }
                configured = true;
                foreach (var row in targetRows.Where(row => Matches(row, context, descriptor.DeptMatch)))
                {
                    mask |= row.Actions;
                }
            }
            decisions[id] = new ResourceGrantDecision(configured, (mask & actionBit) != 0, mask);
        }
        return decisions;
    }

    public async Task<long[]> GetGrantedResourceIdsAsync(
        ResourceAccessDescriptor descriptor,
        ResourceAccessContext context,
        long actionBit,
        CancellationToken ct = default)
    {
        // 仅用于 SupportsInheritance=false 的资源做列表过滤：直接按资源类型扫描授权行，
        // 在内存中按主体匹配（部门链匹配无法可靠下推到 SQL）；有继承的资源请用 EvaluateAsync。
        var rows = await fsql.Select<ResourceGrant>()
            .Where(a => a.ResourceType == descriptor.ResourceType)
            .ToListAsync(ct);
        return rows.Where(row => (row.Actions & actionBit) != 0
                                 && Matches(row, context, descriptor.DeptMatch))
            .Select(a => a.ResourceId)
            .Distinct()
            .ToArray();
    }

    private async Task<Dictionary<long, IReadOnlyList<ResourceGrantTarget>>> ResolveTargetsAsync(
        ResourceAccessDescriptor descriptor, long[] ids, CancellationToken ct)
    {
        var map = new Dictionary<long, IReadOnlyList<ResourceGrantTarget>>(ids.Length);
        if (descriptor.SupportsInheritance)
        {
            if (!Resolvers.TryGetValue(descriptor.ResourceType, out var resolver))
            {
                // 描述符声明继承但模块未注册解析器：硬失败，避免静默退化为只匹配自身。
                throw new InvalidOperationException(
                    $"资源 {descriptor.ResourceType} 声明 SupportsInheritance 但缺少 IResourceGrantInheritanceResolver");
            }
            var resolved = await resolver.ResolveTargetsAsync(ids, ct);
            foreach (var id in ids)
            {
                map[id] = resolved.TryGetValue(id, out var targets) && targets.Count > 0
                    ? targets
                    : [new ResourceGrantTarget(descriptor.ResourceType, id)];
            }
            return map;
        }
        foreach (var id in ids)
        {
            map[id] = [new ResourceGrantTarget(descriptor.ResourceType, id)];
        }
        return map;
    }

    private async Task<Dictionary<(string ResourceType, long ResourceId), List<ResourceGrant>>> LoadRowsAsync(
        IEnumerable<ResourceGrantTarget> targets, CancellationToken ct)
    {
        var result = new Dictionary<(string ResourceType, long ResourceId), List<ResourceGrant>>();
        foreach (var group in targets.GroupBy(a => a.ResourceType, StringComparer.Ordinal))
        {
            var resourceIds = group.Select(a => a.ResourceId).Distinct().ToArray();
            if (resourceIds.Length == 0)
            {
                continue;
            }
            var rows = await fsql.Select<ResourceGrant>()
                .Where(a => a.ResourceType == group.Key && resourceIds.Contains(a.ResourceId))
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                var key = (row.ResourceType, row.ResourceId);
                if (!result.TryGetValue(key, out var list))
                {
                    list = [];
                    result[key] = list;
                }
                list.Add(row);
            }
        }
        return result;
    }

    private static bool Matches(ResourceGrant row, ResourceAccessContext context, ResourceDeptMatch deptMatch)
        => row.SubjectType switch
        {
            ResourceGrantSubjects.Everyone => true,
            ResourceGrantSubjects.User => context.UserId == row.SubjectId,
            ResourceGrantSubjects.Role => context.RoleIds.Contains(row.SubjectId),
            ResourceGrantSubjects.Dept => deptMatch == ResourceDeptMatch.Exact
                ? context.DeptId == row.SubjectId
                : context.DeptChainIds.Contains(row.SubjectId),
            _ => false
        };

    private static List<ResourceGrantItem> Normalize(ResourceAccessDescriptor descriptor,
        IReadOnlyList<ResourceGrantItem> items)
    {
        var normalized = new List<ResourceGrantItem>(items.Count);
        var seen = new HashSet<(int SubjectType, long SubjectId)>();
        foreach (var item in items)
        {
            if (!descriptor.AllowedSubjects.Contains(item.SubjectType))
            {
                throw new DomainException($"资源 {descriptor.ResourceType} 不支持该授权主体类型：{item.SubjectType}");
            }
            var subjectId = item.SubjectType == ResourceGrantSubjects.Everyone ? 0 : item.SubjectId;
            if (item.SubjectType != ResourceGrantSubjects.Everyone && subjectId <= 0)
            {
                throw new DomainException("授权主体 ID 无效");
            }
            if (item.Actions == 0 || (item.Actions & ~descriptor.AllActionBits) != 0)
            {
                throw new DomainException("授权动作不合法");
            }
            if (!seen.Add((item.SubjectType, subjectId)))
            {
                throw new DomainException("同一授权主体不能重复配置");
            }
            normalized.Add(new ResourceGrantItem(item.SubjectType, subjectId, item.Actions));
        }
        return normalized;
    }

    private async Task EnsureSubjectsEnabledAsync(IReadOnlyList<ResourceGrantItem> items, CancellationToken ct)
    {
        var userIds = items.Where(a => a.SubjectType == ResourceGrantSubjects.User)
            .Select(a => a.SubjectId).Distinct().ToArray();
        await EnsureEnabledAsync(userIds, "授权用户不存在或已停用",
            directory.GetEnabledUserIdsAsync, ct);

        var roleIds = items.Where(a => a.SubjectType == ResourceGrantSubjects.Role)
            .Select(a => a.SubjectId).Distinct().ToArray();
        await EnsureEnabledAsync(roleIds, "授权角色不存在或已停用",
            directory.GetEnabledRoleIdsAsync, ct);

        var deptIds = items.Where(a => a.SubjectType == ResourceGrantSubjects.Dept)
            .Select(a => a.SubjectId).Distinct().ToArray();
        await EnsureEnabledAsync(deptIds, "授权部门不存在或已停用",
            directory.GetEnabledDeptIdsAsync, ct);
    }

    /// <summary>批量校验主体存在且启用：任一 id 未命中即整体拒绝，避免部分生效</summary>
    private static async Task EnsureEnabledAsync(IReadOnlyCollection<long> ids, string errorMessage,
        Func<IReadOnlyCollection<long>, CancellationToken, Task<IReadOnlyList<long>>> fetch,
        CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var enabled = (await fetch(ids, ct)).ToHashSet();
        if (ids.Any(id => !enabled.Contains(id)))
        {
            throw new DomainException(errorMessage);
        }
    }
}
