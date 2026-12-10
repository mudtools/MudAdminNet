using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests;

/// <summary>
/// 记忆向量后端（PRD-23 §3.4）：单集合命名、Provider 分派与 BuiltIn 归属过滤/余弦排序。
/// </summary>
public sealed class AiMemoryVectorStoreTests
{
    private const long UserId = 9;
    private const long AgentId = 7;

    private static AiMemoryVectorStore BuildStore(string provider = AiVectorStoreOptions.BuiltIn, string prefix = "mudadmin_ai")
        => new(Options.Create(new AiVectorStoreOptions { Provider = provider, CollectionPrefix = prefix }),
            Substitute.For<System.Net.Http.IHttpClientFactory>());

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
            new AiMemoryVectorRecord("mem_1", 1, UserId, null, new float[] { 1f, 0f }),
            new AiMemoryVectorRecord("mem_2", 2, UserId, AgentId, new float[] { 1f, 0f }),
            new AiMemoryVectorRecord("mem_3", 3, UserId, 999, new float[] { 1f, 0f }),
            new AiMemoryVectorRecord("mem_4", 4, 888, null, new float[] { 1f, 0f })
        ]);

        var hits = await inner.SearchAsync(new float[] { 1f, 0f }, 10, new AiMemoryVectorFilter(UserId, AgentId));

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
            new AiMemoryVectorRecord("mem_1", 1, UserId, null, new float[] { 1f, 0f }),
            new AiMemoryVectorRecord("mem_2", 2, UserId, AgentId, new float[] { 1f, 0f })
        ]);

        var hits = await inner.SearchAsync(new float[] { 1f, 0f }, 10, new AiMemoryVectorFilter(UserId, null));

        var hit = Assert.Single(hits);
        Assert.Equal(1, hit.MemoryId);
    }

    [Fact]
    public async Task 删除应移除对应点()
    {
        var inner = new BuiltInMemoryStore();
        await inner.EnsureCollectionAsync(2);
        await inner.UpsertAsync([new AiMemoryVectorRecord("mem_1", 1, UserId, null, new float[] { 1f, 0f })]);
        await inner.DeleteAsync(["mem_1"]);

        Assert.Empty(await inner.SearchAsync(new float[] { 1f, 0f }, 10, new AiMemoryVectorFilter(UserId, null)));
    }
}
