using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed class WorkflowStartAuthorizerTests
{
    private const long UserId = 7;

    [Fact]
    public void 模块注册_按配置绑定未配置策略()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{WorkflowStartScopeOptions.SectionName}:UnconfiguredPolicy"] =
                    WorkflowStartScopeOptions.Everyone
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminWorkflowModule(configuration);

        using var provider = services.BuildServiceProvider();

        Assert.Equal(WorkflowStartScopeOptions.Everyone,
            provider.GetRequiredService<IOptions<WorkflowStartScopeOptions>>().Value.UnconfiguredPolicy);
    }

    [Theory]
    [InlineData("Nobody")]
    [InlineData("")]
    public void 模块注册_非法未配置策略拒绝启动(string policy)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{WorkflowStartScopeOptions.SectionName}:UnconfiguredPolicy"] = policy
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminWorkflowModule(configuration);

        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<WorkflowStartScopeOptions>>().Value);
    }

    [Theory]
    [InlineData(FlowStartScopeSubject.Everyone, 0, true)]
    [InlineData(FlowStartScopeSubject.Role, 42, true)]
    [InlineData(FlowStartScopeSubject.Role, 99, false)]
    [InlineData(FlowStartScopeSubject.Dept, 500, true)]
    [InlineData(FlowStartScopeSubject.Dept, 999, false)]
    [InlineData(FlowStartScopeSubject.User, UserId, true)]
    [InlineData(FlowStartScopeSubject.User, 8, false)]
    public async Task 四类主体_按实时目录匹配(int subjectType, long subjectId, bool expected)
    {
        var rows = new[] { Row(100, subjectType, subjectId) };
        var authorizer = CreateAuthorizer(rows, directory: CreateDirectory());

        var visible = await authorizer.GetVisibleDefinitionIdsAsync([100], CancellationToken.None);

        Assert.Equal(expected, visible.Contains(100));
    }

    [Theory]
    [InlineData(WorkflowStartScopeOptions.AdminOnly)]
    [InlineData(WorkflowStartScopeOptions.Everyone)]
    public async Task 已配置但不命中_两种默认策略均不回落全员(string policy)
    {
        var authorizer = CreateAuthorizer([Row(100, FlowStartScopeSubject.Role, 99)],
            policy, CreateDirectory());

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            authorizer.EnsureCanStartAsync(100, CancellationToken.None));

        Assert.Equal(HttpStatus.Forbidden, error.Code);
    }

    [Theory]
    [InlineData(WorkflowStartScopeOptions.AdminOnly, false)]
    [InlineData(WorkflowStartScopeOptions.Everyone, true)]
    public async Task 未配置范围_按启动策略决定可见性(string policy, bool expected)
    {
        var authorizer = CreateAuthorizer([], policy, CreateDirectory());

        var visible = await authorizer.GetVisibleDefinitionIdsAsync([100], CancellationToken.None);

        Assert.Equal(expected, visible.Contains(100));
    }

    [Fact]
    public async Task 停用用户_即使默认全员也不可见()
    {
        var authorizer = CreateAuthorizer([], WorkflowStartScopeOptions.Everyone,
            CreateDirectory(enabledUsers: []));

        var visible = await authorizer.GetVisibleDefinitionIdsAsync([100], CancellationToken.None);

        Assert.Empty(visible);
    }

    [Fact]
    public async Task 超管_绕过范围与用户目录实时校验()
    {
        var scopes = Substitute.For<IFlowStartScopeRepository>();
        var directory = Substitute.For<ISystemDirectory>();
        var authorizer = new WorkflowStartAuthorizer(scopes, directory,
            new TestCurrentUser(UserId, admin: true),
            Options.Create(new WorkflowStartScopeOptions()));

        var visible = await authorizer.GetVisibleDefinitionIdsAsync([101, 100, 101], CancellationToken.None);
        await authorizer.EnsureCanStartAsync(999, CancellationToken.None);

        Assert.Equal([100L, 101L], visible.Order());
        await scopes.DidNotReceive().GetEffectiveForDefinitionsAsync(
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        await directory.DidNotReceive().GetEnabledUserIdsAsync(
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 部门授权_本人及祖先部门均命中且停用祖先被过滤()
    {
        var rows = new[]
        {
            Row(100, FlowStartScopeSubject.Dept, 510),
            Row(101, FlowStartScopeSubject.Dept, 500),
            Row(102, FlowStartScopeSubject.Dept, 100)
        };
        var directory = CreateDirectory(deptId: 510, deptChain: [510, 500, 100], enabledDepts: [510, 500]);
        var authorizer = CreateAuthorizer(rows, directory: directory);

        var visible = await authorizer.GetVisibleDefinitionIdsAsync([100, 101, 102], CancellationToken.None);

        Assert.Equal([100L, 101L], visible);
    }

    [Fact]
    public async Task 角色停用后_同一次授权立即失效()
    {
        var rows = new[] { Row(100, FlowStartScopeSubject.Role, 42) };
        var directory = CreateDirectory(roles: []);
        var authorizer = CreateAuthorizer(rows, directory: directory);

        var visible = await authorizer.GetVisibleDefinitionIdsAsync([100], CancellationToken.None);

        Assert.Empty(visible);
        await directory.Received().GetUserRoleIdsAsync(UserId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 同定义命中全员或用户时不再查询角色与部门目录()
    {
        var rows = new[]
        {
            Row(100, FlowStartScopeSubject.Everyone, 0),
            Row(100, FlowStartScopeSubject.Role, 42),
            Row(100, FlowStartScopeSubject.Dept, 500),
            Row(101, FlowStartScopeSubject.User, UserId),
            Row(101, FlowStartScopeSubject.Role, 99)
        };
        var directory = CreateDirectory();
        var authorizer = CreateAuthorizer(rows, directory: directory);

        var visible = await authorizer.GetVisibleDefinitionIdsAsync([100, 101], CancellationToken.None);

        Assert.Equal([100L, 101L], visible);
        await directory.DidNotReceive().GetUserRoleIdsAsync(UserId, Arg.Any<CancellationToken>());
        await directory.DidNotReceive().GetUserDeptIdAsync(UserId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 定义与分类规则_任一命中即可见()
    {
        var rows = new[]
        {
            Row(100, FlowStartScopeSubject.User, 8),
            Row(100, FlowStartScopeSubject.Role, 42, categoryId: 500),
            Row(101, FlowStartScopeSubject.User, 8)
        };
        var authorizer = CreateAuthorizer(rows, directory: CreateDirectory());

        var visible = await authorizer.GetVisibleDefinitionIdsAsync([100, 101], CancellationToken.None);

        Assert.Equal([100L], visible);
    }

    private static WorkflowStartAuthorizer CreateAuthorizer(IReadOnlyList<FlowStartScopeRow> rows,
        string policy = WorkflowStartScopeOptions.AdminOnly, ISystemDirectory? directory = null)
    {
        var scopes = Substitute.For<IFlowStartScopeRepository>();
        scopes.GetEffectiveForDefinitionsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(rows));
        return new WorkflowStartAuthorizer(scopes, directory ?? CreateDirectory(),
            new TestCurrentUser(UserId), Options.Create(new WorkflowStartScopeOptions
            {
                UnconfiguredPolicy = policy
            }));
    }

    private static ISystemDirectory CreateDirectory(long[]? roles = null, long? deptId = null,
        long[]? deptChain = null, long[]? enabledDepts = null, long[]? enabledUsers = null)
    {
        roles ??= [42];
        enabledUsers ??= [UserId];
        deptId ??= 510;
        deptChain ??= [510, 500, 100];
        enabledDepts ??= [510, 500, 100];
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(call.ArgAt<IReadOnlyCollection<long>>(0)
                .Intersect(enabledUsers).ToArray()));
        directory.GetUserRoleIdsAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>(roles));
        directory.GetUserDeptIdAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(deptId));
        directory.GetDeptChainAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>(deptChain ?? []));
        directory.GetEnabledDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(call.ArgAt<IReadOnlyCollection<long>>(0)
                .Intersect(enabledDepts ?? []).ToArray()));
        return directory;
    }

    private static FlowStartScopeRow Row(long definitionId, int subjectType, long subjectId,
        long? categoryId = null)
        => new(definitionId, categoryId, categoryId is null ? null : $"分类{categoryId}",
            subjectType, subjectId);

    private sealed class TestCurrentUser(long userId, bool admin = false) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = new()
        {
            UserId = admin ? SystemConstants.SuperAdminUserId : userId
        };
    }
}
