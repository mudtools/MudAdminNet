using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;
using MudAdmin.Domain.System;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Quota;

/// <summary>
/// 额度解析矩阵（docs/PRD/Token额度按角色分配与策略化方案.md）：
/// 用户直配 &gt; 组织/授权层取严（部门链就近 + 全部角色）&gt; 全局默认 &gt; 模型默认；
/// 0 = 不限不参与取严，两维独立；角色来自会话，解析不查目录。
/// </summary>
public sealed class AiQuotaResolverTests
{
    private const string ChatModel = "deepseek-chat";
    private const string OtherModel = "qwen-chat";

    [Fact]
    public async Task 用户具体额度优先于其它所有档位()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("User", 7, ChatModel, 10, 100, 1),
                Entry("User", 7, "", 20, 200, 2),
                Entry("Role", 300, ChatModel, 30, 300, 3)
            ],
            deptChain: [10]);

        var limit = await resolver.ResolveAsync(Subject(roles: [300]), ChatModel);

        Assert.Equal(10, limit.CallLimit);
        Assert.Equal(100, limit.TokenLimit);
        Assert.Equal(AiQuotaSource.UserSpecific, limit.Source);
        Assert.Equal("user_specific", limit.SourceCode);
    }

    [Fact]
    public async Task 无用户具体额度时命中用户通配()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("User", 7, "", 20, 200, 2),
                Entry("Dept", 10, ChatModel, 30, 300, 3)
            ],
            deptChain: [10]);

        var limit = await resolver.ResolveAsync(Subject(), ChatModel);

        Assert.Equal(AiQuotaSource.UserWildcard, limit.Source);
        Assert.Equal(20, limit.CallLimit);
    }

    [Fact]
    public async Task 部门链就近命中具体额度且不通配拼接()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("Dept", 10, ChatModel, 30, 300, 3),
                Entry("Dept", 20, "", 40, 400, 4)
            ],
            deptChain: [30, 20, 10]);

        var limit = await resolver.ResolveAsync(Subject(deptId: 30), ChatModel);

        Assert.Equal(AiQuotaSource.DeptSpecific, limit.Source);
        Assert.Equal(30, limit.CallLimit);
    }

    [Fact]
    public async Task 部门链没有具体额度时命中就近通配()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("Dept", 20, "", 40, 400, 4),
                Entry("Dept", 10, "", 50, 500, 5)
            ],
            deptChain: [30, 20, 10]);

        var limit = await resolver.ResolveAsync(Subject(deptId: 30), ChatModel);

        Assert.Equal(AiQuotaSource.DeptWildcard, limit.Source);
        Assert.Equal(40, limit.CallLimit);
    }

    [Fact]
    public async Task 多角色按维度取严()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("Role", 300, ChatModel, 30, 300, 3),
                Entry("Role", 400, ChatModel, 50, 200, 4)
            ]);

        var limit = await resolver.ResolveAsync(Subject(deptId: null, roles: [300, 400]), ChatModel);

        Assert.Equal(30, limit.CallLimit);
        Assert.Equal(200, limit.TokenLimit);
        Assert.Equal(AiQuotaSource.RoleSpecific, limit.Source);
    }

    [Fact]
    public async Task 维度为0不参与取严且两维独立()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("Role", 300, ChatModel, 0, 100, 3),
                Entry("Role", 400, ChatModel, 20, 0, 4)
            ]);

        var limit = await resolver.ResolveAsync(Subject(deptId: null, roles: [300, 400]), ChatModel);

        Assert.Equal(20, limit.CallLimit);
        Assert.Equal(100, limit.TokenLimit);
    }

    [Fact]
    public async Task 部门与角色同时命中时取严且来源为更严的角色()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("Dept", 10, ChatModel, 1000, 100000, 1),
                Entry("Role", 300, ChatModel, 200, 20000, 2)
            ],
            deptChain: [10]);

        var limit = await resolver.ResolveAsync(Subject(deptId: 10, roles: [300]), ChatModel);

        Assert.Equal(200, limit.CallLimit);
        Assert.Equal(AiQuotaSource.RoleSpecific, limit.Source);
    }

    [Fact]
    public async Task 部门与角色同值时按部门优先稳定决策()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("Dept", 10, ChatModel, 200, 20000, 9),
                Entry("Role", 300, ChatModel, 200, 20000, 8)
            ],
            deptChain: [10]);

        var limit = await resolver.ResolveAsync(Subject(deptId: 10, roles: [300]), ChatModel);

        Assert.Equal(AiQuotaSource.DeptSpecific, limit.Source);
    }

    [Fact]
    public async Task 用户直配不被更严角色覆盖但试算可见候选()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("User", 7, ChatModel, 100, 1000, 1),
                Entry("Role", 300, ChatModel, 20, 200, 2)
            ]);

        var subject = Subject(deptId: null, roles: [300]);
        var normal = await resolver.ResolveAsync(subject, ChatModel);
        var explained = await resolver.ResolveAsync(subject, ChatModel, explain: true);

        Assert.Equal(100, normal.CallLimit);
        Assert.Equal(AiQuotaSource.UserSpecific, explained.Source);
        Assert.Equal(normal.CallLimit, explained.CallLimit);
        var role = Assert.Single(explained.Contributors, item => item.Source == "role_specific");
        Assert.Equal(20, role.CallLimit);
        Assert.False(role.AppliedCall);
    }

    [Fact]
    public async Task 全局具体优先于通配再回落模型默认()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("Global", 0, ChatModel, 3000, 30000, 1),
                Entry("Global", 0, "", 5000, 50000, 2)
            ]);

        var specific = await resolver.ResolveAsync(Subject(deptId: null), ChatModel);
        var wildcard = await resolver.ResolveAsync(Subject(deptId: null), OtherModel);

        Assert.Equal(AiQuotaSource.GlobalSpecific, specific.Source);
        Assert.Equal(3000, specific.CallLimit);
        Assert.Equal(AiQuotaSource.GlobalWildcard, wildcard.Source);
        Assert.Equal(5000, wildcard.CallLimit);
    }

    [Fact]
    public async Task 全部档位未命中时回落模型默认额度()
    {
        var resolver = await BuildResolverAsync(
            [Entry("User", 8, "", 99, 999, 6)],
            model: Descriptor(dailyCallLimit: 5, dailyTokenLimit: 50));

        var limit = await resolver.ResolveAsync(Subject(deptId: 10), ChatModel);

        Assert.Equal(new AiQuotaLimit(5, 50, AiQuotaSource.ModelDefault), limit);
    }

    [Fact]
    public async Task 角色来自会话因此解析不查角色目录()
    {
        var directory = Substitute.For<ISystemDirectory>();
        var resolver = await BuildResolverAsync(
            [Entry("Role", 300, ChatModel, 30, 300, 3)],
            directory: directory);

        var limit = await resolver.ResolveAsync(Subject(deptId: null, roles: [300]), ChatModel);

        Assert.Equal(30, limit.CallLimit);
        await directory.DidNotReceiveWithAnyArgs().GetUserRoleIdsAsync(default, default);
    }

    [Fact]
    public async Task 试算主结果与普通解析完全一致()
    {
        var resolver = await BuildResolverAsync(
            [
                Entry("Dept", 10, ChatModel, 100, 1000, 1),
                Entry("Role", 300, "", 60, 600, 2),
                Entry("Global", 0, "", 500, 5000, 3)
            ],
            deptChain: [10]);

        var subject = Subject(deptId: 10, roles: [300]);
        var normal = await resolver.ResolveAsync(subject, ChatModel);
        var explained = await resolver.ResolveAsync(subject, ChatModel, explain: true);

        Assert.Equal(normal.CallLimit, explained.CallLimit);
        Assert.Equal(normal.TokenLimit, explained.TokenLimit);
        Assert.Equal(normal.Source, explained.Source);
        Assert.NotEmpty(explained.Contributors);
        Assert.Contains(explained.Contributors, item => item.Source == "model_default");
    }

    [Fact]
    public async Task 变更失效后会重新读取最新配置()
    {
        var store = Substitute.For<IAiQuotaStore>();
        store.ListAllAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuotaEntry>>([Entry("User", 7, ChatModel, 10, 100, 1)]));
        var resolver = BuildResolver(store, deptChain: null);

        var before = await resolver.ResolveAsync(Subject(deptId: null), ChatModel);
        resolver.Invalidate();
        var after = await resolver.ResolveAsync(Subject(deptId: null), ChatModel);

        Assert.Equal(before, after);
        await store.Received(2).ListAllAsync(Arg.Any<CancellationToken>());
    }

    private static AiQuotaSubject Subject(long userId = 7, long? deptId = 10, long[]? roles = null)
        => new(userId, deptId, roles ?? []);

    private static AiQuotaEntry Entry(string subjectType, long subjectId, string modelKey, int callLimit,
        int tokenLimit, long id)
        => new(id, 100 + id, $"策略{id}", callLimit, tokenLimit, null, subjectType, subjectId, modelKey, null);

    private static AiModelDescriptor Descriptor(int dailyCallLimit = 0, int dailyTokenLimit = 0) =>
        new(1, ChatModel, "DeepSeek", "deepseek", "https://api.deepseek.com", ChatModel, null, 60, 10, null,
            false, false, null, dailyCallLimit, dailyTokenLimit);

    /// <summary>搭建解析器：快照经 <c>IAiQuotaStore</c> 注入（真实加载路径），部门链由目录端口提供。</summary>
    private static Task<AiQuotaResolver> BuildResolverAsync(IReadOnlyList<AiQuotaEntry> entries,
        AiModelDescriptor? model = null, IReadOnlyList<long>? deptChain = null,
        ISystemDirectory? directory = null)
    {
        var store = Substitute.For<IAiQuotaStore>();
        store.ListAllAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(entries));
        return Task.FromResult(BuildResolver(store, model, deptChain, directory));
    }

    private static AiQuotaResolver BuildResolver(IAiQuotaStore store, AiModelDescriptor? model = null,
        IReadOnlyList<long>? deptChain = null, ISystemDirectory? directory = null)
    {
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IAiQuotaStore)).Returns(store);
        var resolvedDirectory = directory ?? Substitute.For<ISystemDirectory>();
        resolvedDirectory.GetDeptChainAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(deptChain ?? (IReadOnlyList<long>)[]));
        provider.GetService(typeof(ISystemDirectory)).Returns(resolvedDirectory);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(provider);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        var registry = Substitute.For<IAiModelRegistry>();
        registry.FindAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(model));

        var bus = Substitute.For<IPubSubBus>();

        return new AiQuotaResolver(scopeFactory, registry, bus, NullLogger<AiQuotaResolver>.Instance);
    }
}
