using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.SharedKernel.Exceptions;

using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application;

/// <summary>知识库可见性校验端口：列表、详情、文档子资源、原文读取与引用过滤共用。</summary>
public interface IAiKnowledgeAccessGuard
{
    Task<ISelect<AiKnowledgeEntity>> ApplyVisibilityAsync(long actionBit, CancellationToken ct = default);

    Task<bool> CanAccessAsync(long knowledgeId, long actionBit, CancellationToken ct = default);

    Task EnsureAsync(long knowledgeId, long actionBit, CancellationToken ct = default);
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
    public async Task<ISelect<AiKnowledgeEntity>> ApplyVisibilityAsync(long actionBit,
        CancellationToken ct = default)
    {
        var select = fsql.Select<AiKnowledgeEntity>();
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
        var grantedIds = await grants.GetGrantedResourceIdsAsync(descriptor, context, actionBit, ct);
        var action = descriptor.Actions.First(a => a.Bit == actionBit);
        if (action.Fallback != ResourceActionFallback.DataScope)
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
}
