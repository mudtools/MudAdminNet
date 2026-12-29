using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Modules.AiKnowledge.Persistence.MemoryStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.VectorStores;

/// <summary>
/// 记忆向量后端：单集合命名、Provider 分派与 BuiltIn 归属过滤/余弦排序。
/// </summary>
public sealed class AiMemoryVectorStoreTests
{
    private const long UserId = 9;
    private const long AgentId = 7;

    /// <summary>二维单位向量 X（测试夹具共享只读实例，CA1861）。</summary>
    private static readonly float[] UnitX = [1f, 0f];

    private static AiMemoryVectorStore BuildStore(string provider = AiVectorStoreOptions.BuiltIn, string prefix = "mudadmin_ai")
        => new(Options.Create(new AiVectorStoreOptions { Provider = provider, CollectionPrefix = prefix }),
            Substitute.For<IOutboundHttpClient>());

    [Fact]
    public void 集合命名应为前缀加memory且点标识带mem前缀()
    {
        Assert.Equal("mudadmin_ai_memory", AiMemoryVectorKeys.CollectionName("mudadmin_ai"));
        Assert.Equal("mem_123", AiMemoryVectorKeys.PointId(123));
    }

    [Theory]
    [InlineData(AiVectorStoreOptions.BuiltIn), InlineData(AiVectorStoreOptions.PgVector)]
    [InlineData(AiVectorStoreOptions.Qdrant)]
    public void 应按部署Provider分派后端(string provider)
    {
        var store = BuildStore(provider);

        Assert.Equal(provider, store.Provider);
    }

    [Fact]
    public async Task 内置后端应按归属过滤并按余弦返回()
    {
        var inner = new BuiltInMemoryStore();
        await inner.EnsureCollectionAsync(2);
        await inner.UpsertAsync(
        [
            new AiMemoryVectorRecord("mem_1", 1, UserId, null, UnitX),
            new AiMemoryVectorRecord("mem_2", 2, UserId, AgentId, UnitX),
            new AiMemoryVectorRecord("mem_3", 3, UserId, 999, UnitX),
            new AiMemoryVectorRecord("mem_4", 4, 888, null, UnitX)
        ]);

        var hits = await inner.SearchAsync(UnitX, 10, new AiMemoryVectorFilter(UserId, AgentId));

        Assert.Equal([1L, 2L], hits.Select(hit => hit.MemoryId).OrderBy(id => id));
        Assert.All(hits, hit => Assert.True(hit.Score > 0.99));
    }

    [Fact]
    public async Task 未指定智能体时只召回全局记忆()
    {
        var inner = new BuiltInMemoryStore();
        await inner.EnsureCollectionAsync(2);
        await inner.UpsertAsync(
        [
            new AiMemoryVectorRecord("mem_1", 1, UserId, null, UnitX),
            new AiMemoryVectorRecord("mem_2", 2, UserId, AgentId, UnitX)
        ]);

        var hits = await inner.SearchAsync(UnitX, 10, new AiMemoryVectorFilter(UserId, null));

        var hit = Assert.Single(hits);
        Assert.Equal(1, hit.MemoryId);
    }

    [Fact]
    public async Task 删除应移除对应点()
    {
        var inner = new BuiltInMemoryStore();
        await inner.EnsureCollectionAsync(2);
        await inner.UpsertAsync([new AiMemoryVectorRecord("mem_1", 1, UserId, null, UnitX)]);
        await inner.DeleteAsync(["mem_1"]);

        Assert.Empty(await inner.SearchAsync(UnitX, 10, new AiMemoryVectorFilter(UserId, null)));
    }
}
