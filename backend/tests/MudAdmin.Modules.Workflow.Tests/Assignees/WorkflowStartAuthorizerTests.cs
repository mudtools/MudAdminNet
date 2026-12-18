using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed class WorkflowStartAuthorizerTests
{
    private const long UserId = 7;

    [Fact]
    public void 模块注册_按配置绑定未配置策略()
    {
        var configuration = BuildConfiguration(WorkflowStartScopeOptions.Everyone);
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
        var configuration = BuildConfiguration(policy);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminWorkflowModule(configuration);

        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<WorkflowStartScopeOptions>>().Value);
    }

    [Fact]
    public async Task 管理员可见全部候选()
    {
        var authorizer = Create(TestUser.Admin(), WorkflowStartScopeOptions.AdminOnly, _ => Denied);
        Assert.Equal([1L, 2L], await authorizer.GetVisibleDefinitionIdsAsync([1, 2]));
    }

    [Fact]
    public async Task 未配置且默认仅管理员时普通用户不可见()
    {
        var authorizer = Create(TestUser.Normal(), WorkflowStartScopeOptions.AdminOnly, _ => Unconfigured);
        Assert.Empty(await authorizer.GetVisibleDefinitionIdsAsync([1, 2]));
    }

    [Fact]
    public async Task 未配置且全员策略时普通用户可见()
    {
        var authorizer = Create(TestUser.Normal(), WorkflowStartScopeOptions.Everyone, _ => Unconfigured);
        Assert.Equal([1L, 2L], await authorizer.GetVisibleDefinitionIdsAsync([1, 2]));
    }

    [Fact]
    public async Task 已配置但未命中授权时不可见()
    {
        var authorizer = Create(TestUser.Normal(), WorkflowStartScopeOptions.Everyone,
            _ => new ResourceGrantDecision(Configured: true, Granted: false, GrantedActions: 0));
        Assert.Empty(await authorizer.GetVisibleDefinitionIdsAsync([1, 2]));
    }

    [Fact]
    public async Task 命中授权时仅返回被授权定义()
    {
        var authorizer = Create(TestUser.Normal(), WorkflowStartScopeOptions.AdminOnly,
            id => id == 2
                ? new ResourceGrantDecision(true, true, WorkflowResourceAccess.StartBit)
                : new ResourceGrantDecision(true, false, 0));
        Assert.Equal([2L], await authorizer.GetVisibleDefinitionIdsAsync([1, 2]));
    }

    [Fact]
    public async Task 停用用户不可见任何定义()
    {
        var authorizer = Create(TestUser.Normal(), WorkflowStartScopeOptions.Everyone,
            _ => new ResourceGrantDecision(true, true, WorkflowResourceAccess.StartBit), userEnabled: false);
        Assert.Empty(await authorizer.GetVisibleDefinitionIdsAsync([1, 2]));
    }

    [Fact]
    public async Task 未命中发起授权时提交必须拒绝()
    {
        var authorizer = Create(TestUser.Normal(), WorkflowStartScopeOptions.Everyone,
            _ => new ResourceGrantDecision(true, false, 0));

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await authorizer.EnsureCanStartAsync(1));
    }

    private static readonly ResourceGrantDecision Denied = new(Configured: true, Granted: false, GrantedActions: 0);
    private static readonly ResourceGrantDecision Unconfigured = new(Configured: false, Granted: false, GrantedActions: 0);

    private static IConfiguration BuildConfiguration(string policy)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{WorkflowStartScopeOptions.SectionName}:UnconfiguredPolicy"] = policy
            })
            .Build();

    private static WorkflowStartAuthorizer Create(ICurrentUser user, string policy,
        Func<long, ResourceGrantDecision> decide, bool userEnabled = true)
    {
        var grants = Substitute.For<IResourceGrantService>();
        grants.EvaluateAsync(Arg.Any<ResourceAccessDescriptor>(), Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<ResourceAccessContext>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<long>>();
                return Task.FromResult<IReadOnlyDictionary<long, ResourceGrantDecision>>(
                    ids.ToDictionary(id => id, decide));
            });
        var contexts = Substitute.For<IResourceAccessContextFactory>();
        contexts.CreateAsync(Arg.Any<ResourceAccessDescriptor>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ResourceAccessContext(UserId, false, [1], 10, [10], null)));
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>(userEnabled ? [UserId] : []));

        return new WorkflowStartAuthorizer(grants, contexts, directory, user,
            Options.Create(new WorkflowStartScopeOptions { UnconfiguredPolicy = policy }));
    }

    private sealed class TestUser(LoginUser? loginUser) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = loginUser;

        public static TestUser Normal() => new(new LoginUser { UserId = UserId, DeptId = 10 });

        public static TestUser Admin() => new(new LoginUser
        {
            UserId = UserId,
            DeptId = 10,
            RolePermission = new HashSet<string> { "superadmin" }
        });
    }
}
