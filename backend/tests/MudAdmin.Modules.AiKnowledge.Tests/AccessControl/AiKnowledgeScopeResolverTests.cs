using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.AccessControl;

/// <summary>
/// 知识库作用域解析：库不存在与无权限必须同文案（<c>scope_unavailable</c>，不泄露存在性），
/// 停用库降级为无命中而不是报错，作用域知识集合恒为单元素。
/// </summary>
public sealed class AiKnowledgeScopeResolverTests
{
    private const long KnowledgeId = 77;

    [Fact]
    public async Task 可读的启用库应返回单元素作用域()
    {
        var resolver = Build(Knowledge(KnowledgeId, AiKnowledgeStatus.Enabled), canRead: true);

        var scope = await resolver.ResolveAsync(KnowledgeId);

        Assert.Equal(AiChatScopeKinds.Knowledge, scope.Kind);
        Assert.Equal(KnowledgeId, scope.ScopeId);
        Assert.Equal([KnowledgeId], scope.KnowledgeIds);
        Assert.False(scope.IsDegraded);
        Assert.Equal("制度库", scope.Name);
    }

    [Fact]
    public async Task 库级重排模型应写入作用域配置()
    {
        var knowledge = Knowledge(KnowledgeId, AiKnowledgeStatus.Enabled);
        knowledge.ChangeRerankModel(" rerank-bge ");
        var resolver = Build(knowledge, canRead: true);

        var scope = await resolver.ResolveAsync(KnowledgeId);

        Assert.Equal("rerank-bge", scope.Config.RerankModelKey);
        // 其余召回参数仍是库内问答默认值，与智能体作用域一致。
        Assert.True(scope.Config.RecallEnabled);
        Assert.Equal(5, scope.Config.TopK);
        Assert.Equal(0.2, scope.Config.Threshold);
        Assert.False(scope.Config.StrictNoHit);
    }

    [Fact]
    public async Task 未配置重排模型时作用域配置留空()
    {
        var resolver = Build(Knowledge(KnowledgeId, AiKnowledgeStatus.Enabled), canRead: true);

        var scope = await resolver.ResolveAsync(KnowledgeId);

        Assert.Null(scope.Config.RerankModelKey);
    }

    [Fact]
    public async Task 停用库应降级但不抛异常()
    {
        var resolver = Build(Knowledge(KnowledgeId, AiKnowledgeStatus.Disabled), canRead: true);

        var scope = await resolver.ResolveAsync(KnowledgeId);

        Assert.True(scope.IsDegraded);
        Assert.Equal([KnowledgeId], scope.KnowledgeIds);
    }

    [Fact]
    public async Task 库不存在应报作用域不可用()
    {
        var resolver = Build(null, canRead: true);

        var error = await Assert.ThrowsAsync<AiChatException>(() => resolver.ResolveAsync(KnowledgeId));

        Assert.Equal(AiChatErrorCodes.ScopeUnavailable, error.ErrorCode);
        Assert.Equal("知识库不可用", error.Message);
    }

    [Fact]
    public async Task 无读取权限应与不存在同文案()
    {
        var resolver = Build(Knowledge(KnowledgeId, AiKnowledgeStatus.Enabled), canRead: false);

        var error = await Assert.ThrowsAsync<AiChatException>(() => resolver.ResolveAsync(KnowledgeId));

        Assert.Equal(AiChatErrorCodes.ScopeUnavailable, error.ErrorCode);
        Assert.Equal("知识库不可用", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task 非法标识应报作用域不可用(long knowledgeBaseId)
    {
        var resolver = Build(Knowledge(KnowledgeId, AiKnowledgeStatus.Enabled), canRead: true);

        var error = await Assert.ThrowsAsync<AiChatException>(() => resolver.ResolveAsync(knowledgeBaseId));

        Assert.Equal(AiChatErrorCodes.ScopeUnavailable, error.ErrorCode);
    }

    private static AiKnowledgeScopeResolver Build(AiKnowledgeRow? knowledge, bool canRead)
    {
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(knowledge);
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        guard.CanAccessAsync(KnowledgeId, AiKnowledgeResourceAccess.ReadBit, Arg.Any<CancellationToken>())
            .Returns(canRead);
        return new AiKnowledgeScopeResolver(repository, guard);
    }

    private static AiKnowledgeRow Knowledge(long id, string status)
    {
        var knowledge = AiKnowledgeRow.Create("制度库", "说明", "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = id;
        knowledge.Status = status;
        return knowledge;
    }
}
