using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;

namespace MudAdmin.Infrastructure.Abstractions.Security;

/// <summary>按当前登录用户构建资源授权求值上下文（角色/部门来自认证上下文，部门链按需读取目录）。</summary>
public interface IResourceAccessContextFactory
{
    Task<ResourceAccessContext> CreateAsync(ResourceAccessDescriptor descriptor, CancellationToken ct = default);
}

/// <summary>
/// 默认实现：主体身份只来自 ICurrentUser（认证链路已注入角色与部门）；部门链在需要时查询目录。
/// 不信任前端传入，也不重复查询角色表。
/// </summary>
public sealed class ResourceAccessContextFactory(ICurrentUser currentUser, ISystemDirectory directory)
    : IResourceAccessContextFactory
{
    private bool _deptChainLoaded;
    private long[] _deptChainIds = [];

    public async Task<ResourceAccessContext> CreateAsync(ResourceAccessDescriptor descriptor,
        CancellationToken ct = default)
    {
        var user = currentUser.LoginUser;
        if (user?.UserId is not { } userId)
        {
            return new ResourceAccessContext(null, false, [], null, [], null);
        }

        var allowRole = descriptor.AllowedSubjects.Contains(ResourceGrantSubjects.Role);
        var allowDept = descriptor.AllowedSubjects.Contains(ResourceGrantSubjects.Dept);

        var roleIds = allowRole ? user.Roles.Select(role => role.RoleId).Distinct().ToArray() : [];
        var deptId = allowDept ? user.DeptId : null;
        var deptChain = allowDept && deptId is not null
            ? await LoadDeptChainAsync(deptId.Value, descriptor.DeptMatch, ct)
            : [];

        return new ResourceAccessContext(userId, currentUser.IsAdmin, roleIds, deptId, deptChain, null);
    }

    private async Task<long[]> LoadDeptChainAsync(long deptId, ResourceDeptMatch match, CancellationToken ct)
    {
        if (match == ResourceDeptMatch.Exact)
        {
            return [deptId];
        }
        if (!_deptChainLoaded)
        {
            var chain = await directory.GetDeptChainAsync(deptId, ct);
            _deptChainIds = chain.Count == 0 ? [deptId] : [.. chain];
            _deptChainLoaded = true;
        }
        return _deptChainIds;
    }
}
