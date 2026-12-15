using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Quota;

/// <summary>
/// 额度解析器五档优先级矩阵（docs/PRD/AI用量配额功能完善方案.md）：
/// 用户具体 &gt; 用户通配 &gt; 部门链就近具体 &gt; 部门链就近通配 &gt; 模型默认。
/// 额度只允许配置在对话链路，故「通配」语义只影响模型维度，不影响目标维度。
/// </summary>
public sealed class AiQuotaResolverTests
{
    private const string ChatModel = "deepseek-chat";

    [Fact]
    public async Task 用户具体额度优先于其它所有档位()
    {
        var resolver = await BuildResolverAsync(
        [
            Record(1, AiQuotaTargetType.User, 7, ChatModel, 10, 100),
            Record(2, AiQuotaTargetType.User, 7, "", 20, 200),
            Record(3, AiQuotaTargetType.Dept, 10, ChatModel, 30, 300)
        ], deptChain: [10]);

        var limit = await resolver.ResolveAsync(7, ChatModel, 10, default);

        Assert.Equal(new AiQuotaLimit(10, 100, AiQuotaSource.UserSpecific), limit);
    }

    [Fact]
    public async Task 无用户具体额度时命中用户通配()
    {
        var resolver = await BuildResolverAsync(
        [
            Record(2, AiQuotaTargetType.User, 7, "", 20, 200),
            Record(3, AiQuotaTargetType.Dept, 10, ChatModel, 30, 300)
        ], deptChain: [10]);

        var limit = await resolver.ResolveAsync(7, ChatModel, 10, default);

        Assert.Equal(new AiQuotaLimit(20, 200, AiQuotaSource.UserWildcard), limit);
    }

    [Fact]
    public async Task 无用户配置时按部门链就近命中具体额度()
    {
        var resolver = await BuildResolverAsync(
        [
            // 更远祖先的通配与更近层级的具体同时存在时，先到先停，不允许跨级拼配置
            Record(3, AiQuotaTargetType.Dept, 10, ChatModel, 30, 300),
            Record(4, AiQuotaTargetType.Dept, 10, "", 40, 400)
        ], deptChain: [30, 20, 10]);

        var limit = await resolver.ResolveAsync(7, ChatModel, 30, default);

        Assert.Equal(new AiQuotaLimit(30, 300, AiQuotaSource.DeptSpecific), limit);
    }

    [Fact]
    public async Task 部门链上没有具体额度时命中就近通配()
    {
        var resolver = await BuildResolverAsync(
        [
            Record(4, AiQuotaTargetType.Dept, 20, "", 40, 400),
            Record(5, AiQuotaTargetType.Dept, 10, "", 50, 500)
        ], deptChain: [30, 20, 10]);

        var limit = await resolver.ResolveAsync(7, ChatModel, 30, default);

        Assert.Equal(new AiQuotaLimit(40, 400, AiQuotaSource.DeptWildcard), limit);
    }

    [Fact]
    public async Task 全部档位未命中时回落模型默认额度()
    {
        var resolver = await BuildResolverAsync(
        [
            Record(6, AiQuotaTargetType.User, 8, "", 99, 999)
        ],
        model: Descriptor(dailyCallLimit: 5, dailyTokenLimit: 50));

        var limit = await resolver.ResolveAsync(7, ChatModel, 10, default);

        Assert.Equal(new AiQuotaLimit(5, 50, AiQuotaSource.ModelDefault), limit);
    }

    [Fact]
    public async Task 未传部门时不解析部门级直接回落模型默认()
    {
        var resolver = await BuildResolverAsync(
        [
            Record(3, AiQuotaTargetType.Dept, 10, ChatModel, 30, 300)
        ],
        model: Descriptor(dailyCallLimit: 5, dailyTokenLimit: 50));

        var limit = await resolver.ResolveAsync(7, ChatModel, null, default);

        Assert.Equal(AiQuotaSource.ModelDefault, limit.Source);
    }

    [Fact]
    public async Task 变更失效后会重新读取最新配置()
    {
        var store = Substitute.For<IAiQuotaStore>();
        store.ListAllAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuotaRecord>>(
            [
                Record(1, AiQuotaTargetType.User, 7, ChatModel, 10, 100)
            ]));
        var resolver = BuildResolver(store, deptChain: null);

        var before = await resolver.ResolveAsync(7, ChatModel, 10, default);
        resolver.Invalidate();
        var after = await resolver.ResolveAsync(7, ChatModel, 10, default);

        Assert.Equal(before, after);
        await store.Received(2).ListAllAsync(Arg.Any<CancellationToken>());
    }

    private static AiQuotaRecord Record(long id, AiQuotaTargetType type, long targetId, string modelKey,
        int callLimit, int tokenLimit)
        => new(id, type.ToString(), targetId, modelKey, callLimit, tokenLimit, null, null, null);

    private static AiModelDescriptor Descriptor(int dailyCallLimit = 0, int dailyTokenLimit = 0) =>
        new(1, ChatModel, "DeepSeek", "deepseek", "https://api.deepseek.com", ChatModel, null, 60, 10, null,
            false, false, null, dailyCallLimit, dailyTokenLimit);

    /// <summary>搭建解析器：快照经 <c>IAiQuotaStore</c> 注入（真实加载路径），部门链由目录端口提供。</summary>
    private static Task<AiQuotaResolver> BuildResolverAsync(IReadOnlyList<AiQuotaRecord> records,
        AiModelDescriptor? model = null, IReadOnlyList<long>? deptChain = null)
    {
        var store = Substitute.For<IAiQuotaStore>();
        store.ListAllAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(records));
        return Task.FromResult(BuildResolver(store, model, deptChain));
    }

    private static AiQuotaResolver BuildResolver(IAiQuotaStore store, AiModelDescriptor? model = null,
        IReadOnlyList<long>? deptChain = null)
    {
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IAiQuotaStore)).Returns(store);
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetDeptChainAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(deptChain ?? (IReadOnlyList<long>)[]));
        provider.GetService(typeof(ISystemDirectory)).Returns(directory);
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
