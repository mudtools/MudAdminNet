using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Persistence.FreeSql.Persistence.ResourceAuthorization;

namespace MudAdmin.Modules.AiKnowledge.Tests.Testing;

/// <summary>测试用知识库可见性守卫：真实授权服务 + 固定目录数据，避免每个用例重复搭建。</summary>
internal static class AiKnowledgeAccessGuardFactory
{
    public static AiKnowledgeAccessGuard Create(IFreeSql fsql, ICurrentUser currentUser, long deptId = 100)
    {
        var descriptor = AiKnowledgeResourceAccess.Descriptor;
        var catalog = Substitute.For<IResourceAccessCatalog>();
        catalog.GetDescriptor(descriptor.ResourceType).Returns(descriptor);
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetUserRoleIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([1]));
        directory.GetUserDeptIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(deptId));
        directory.GetDeptChainAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([deptId]));
        directory.GetEnabledDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>([.. call.Arg<IReadOnlyCollection<long>>()]));
        var grants = new ResourceGrantService(fsql, catalog, directory, []);
        return new AiKnowledgeAccessGuard(fsql, currentUser, Substitute.For<IDataScopeService>(), grants,
            new ResourceAccessContextFactory(currentUser, directory));
    }
}

internal sealed class FixedAiUser(long userId, long deptId = 100) : ICurrentUser
{
    public LoginUser? LoginUser { get; } = new()
    {
        UserId = userId,
        DeptId = deptId,
        Roles = [new RoleDto(1, "测试角色", "tester", "5", "0")]
    };

    public bool IsLoggedIn => true;
    public long? UserId => LoginUser?.UserId;
    public long? DeptId => LoginUser?.DeptId;
    public string? ClientId => null;
    public bool IsAdmin => false;
}
