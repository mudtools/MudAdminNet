using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// Claim Filter 库级门禁（FR-E.3）：任一涉及库显式开启即启用；未声明与解析失败均不启用。
/// </summary>
public sealed class AiKnowledgeClaimFilterScopeTests
{
    [Fact]
    public async Task 任一库开启时应启用()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListRetrievalSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([
                new AiKnowledgeRetrievalSetting(1, null, null, false, null, null),
                new AiKnowledgeRetrievalSetting(2, null, null, false, null, true)
            ]);
        var scope = Create(readStore);

        Assert.True(await scope.IsEnabledAsync([1, 2]));
    }

    [Fact]
    public async Task 全部未声明或关闭时不应启用()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListRetrievalSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([
                new AiKnowledgeRetrievalSetting(1, null, null, false, null, null),
                new AiKnowledgeRetrievalSetting(2, null, null, false, null, false)
            ]);
        var scope = Create(readStore);

        Assert.False(await scope.IsEnabledAsync([1, 2]));
    }

    [Fact]
    public async Task 读库异常应降级为不启用()
    {
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListRetrievalSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<AiKnowledgeRetrievalSetting>>(_ => throw new InvalidOperationException("db down"));
        var scope = Create(readStore);

        Assert.False(await scope.IsEnabledAsync([1]));
    }

    private static AiKnowledgeClaimFilterScope Create(IAiKnowledgeRetrievalReadStore readStore)
        => new(readStore, NullLogger<AiKnowledgeClaimFilterScope>.Instance);
}
