using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;

using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.AccessControl;

/// <summary>知识库可见性校验端口：列表、详情、文档子资源、原文读取与引用过滤共用。</summary>
public interface IAiKnowledgeAccessGuard
{
    Task<ISelect<AiKnowledgeEntity>> ApplyVisibilityAsync(long actionBit, CancellationToken ct = default);

    /// <summary>
    /// 叠加"任一动作授权 + 所有者 + 数据范围"的可见性条件，仅供仓储做存在性/越权兜底。
    /// 具体动作位仍由命令/查询入口的 <see cref="EnsureAsync"/> 或 <see cref="CanAccessAsync"/> 校验。
    /// </summary>
    Task<ISelect<AiKnowledgeEntity>> ApplyAnyAccessAsync(ISelect<AiKnowledgeEntity> query,
        CancellationToken ct = default);

    Task<bool> CanAccessAsync(long knowledgeId, long actionBit, CancellationToken ct = default);

    Task EnsureAsync(long knowledgeId, long actionBit, CancellationToken ct = default);

    /// <summary>批量裁决当前页的行级能力；单页固定 ≤ 4 次批量查询，禁止逐行。</summary>
    Task<IReadOnlyDictionary<long, AiKnowledgeCapabilities>> GetCapabilitiesAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
}

/// <summary>
/// 知识库可见性唯一实现：所有者 + 统一资源授权做加法，查询/读取再与部门数据范围做 OR 兜底。
/// </summary>
public sealed class AiKnowledgeAccessGuard(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IResourceGrantService grants,
    IResourceAccessContextFactory accessContextFactory) : IAiKnowledgeAccessGuard
{
    private const string PermissionKey = "ai:knowledge:list";

    /// <summary>返回叠加了当前用户可见性条件的知识库查询。</summary>
    public Task<ISelect<AiKnowledgeEntity>> ApplyVisibilityAsync(long actionBit,
        CancellationToken ct = default)
    {
        var action = AiKnowledgeResourceAccess.Descriptor.Actions.First(a => a.Bit == actionBit);
        return ApplyVisibilityAsync(fsql.Select<AiKnowledgeEntity>(), action.Bit,
            action.Fallback == ResourceActionFallback.DataScope, ct);
    }

    /// <summary>
    /// 仓储兜底查询：命中任一动作授权、所有者或数据范围即可见。
    /// 系统任务（无登录上下文）由仓储跳过权限条件，不进入本方法。
    /// </summary>
    public Task<ISelect<AiKnowledgeEntity>> ApplyAnyAccessAsync(ISelect<AiKnowledgeEntity> query,
        CancellationToken ct = default)
        => ApplyVisibilityAsync(query, AiKnowledgeResourceAccess.Descriptor.AllActionBits,
            includeDataScope: true, ct);

    private async Task<ISelect<AiKnowledgeEntity>> ApplyVisibilityAsync(ISelect<AiKnowledgeEntity> select,
        long actionBits, bool includeDataScope, CancellationToken ct)
    {
        var user = currentUser.LoginUser;
        if (user?.UserId is not { } userId)
        {
            return select.Where(a => false);
        }
        if (currentUser.IsAdmin)
        {
            return select;
        }

        var descriptor = AiKnowledgeResourceAccess.Descriptor;
        var context = await accessContextFactory.CreateAsync(descriptor, ct);
        var grantedIds = await grants.GetGrantedResourceIdsAsync(descriptor, context, actionBits, ct);
        if (!includeDataScope)
        {
            return select.Where(a => a.OwnerId == userId || grantedIds.Contains(a.Id));
        }

        var deptPredicate = await DataPermissionPredicate.BuildAsync<AiKnowledgeEntity>(currentUser, dataScope,
            a => a.CreateDept, a => a.OwnerId, PermissionKey, ct);
        if (deptPredicate is null)
        {
            return select;
        }
        var visibility = PredicateCombinator.Or<AiKnowledgeEntity>(
            a => a.OwnerId == userId || grantedIds.Contains(a.Id),
            deptPredicate);
        return select.Where(visibility);
    }

    public async Task<bool> CanAccessAsync(long knowledgeId, long actionBit, CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return false;
        }
        return await (await ApplyVisibilityAsync(actionBit, ct))
            .Where(a => a.Id == knowledgeId).AnyAsync(ct);
    }

    public async Task EnsureAsync(long knowledgeId, long actionBit, CancellationToken ct = default)
    {
        if (!await CanAccessAsync(knowledgeId, actionBit, ct))
        {
            throw new NotPermissionException("无权访问该知识库");
        }
    }

    public async Task<IReadOnlyDictionary<long, AiKnowledgeCapabilities>> GetCapabilitiesAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, AiKnowledgeCapabilities>();
        }

        if (currentUser.IsAdmin)
        {
            return ids.ToDictionary(id => id, _ => new AiKnowledgeCapabilities(true, true, true, true));
        }

        if (currentUser.LoginUser?.UserId is null)
        {
            return ids.ToDictionary(id => id, _ => new AiKnowledgeCapabilities(false, false, false, false));
        }

        // 每次 GetVisibleIdsAsync 都是一次批量查询；四个动作固定四次，不随行数增长。
        var canQuery = await GetVisibleIdsAsync(AiKnowledgeResourceAccess.QueryBit, ids, ct);
        var canRead = await GetVisibleIdsAsync(AiKnowledgeResourceAccess.ReadBit, ids, ct);
        var canEdit = await GetVisibleIdsAsync(AiKnowledgeResourceAccess.EditBit, ids, ct);
        var canManage = await GetVisibleIdsAsync(AiKnowledgeResourceAccess.ManageBit, ids, ct);
        return ids.ToDictionary(id => id, id => new AiKnowledgeCapabilities(
            canQuery.Contains(id), canRead.Contains(id), canEdit.Contains(id), canManage.Contains(id)));
    }

    private async Task<HashSet<long>> GetVisibleIdsAsync(long actionBit, long[] ids, CancellationToken ct)
        => (await (await ApplyVisibilityAsync(actionBit, ct))
                .Where(a => ids.Contains(a.Id))
                .ToListAsync(a => a.Id, ct))
            .ToHashSet();
}
