using MudAdmin.Application.System.AiAsset;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Ai.Agent;

/// <summary>可选端口 Null 兜底行为：读取为空、写入无副作用；必须失败的场景抛业务异常。</summary>
public sealed class AiAssetOptionalPortNullTests
{
    [Fact]
    public async Task 子智能体空实现_读取为空且写入与架构初始化无副作用()
    {
        var store = new NullAiAgentSubAgentStore();

        Assert.Empty(await store.GetSubAgentIdsAsync(1));
        Assert.Empty(await store.GetSubAgentIdsByVersionsAsync([1, 2]));
        Assert.False(await store.HasReferencesAsync(1));

        await store.EnsureSchemaAsync();
        await store.ReplaceRefsAsync(1, [1, 2]);
        await store.CopyRefsAsync(1, 2);
    }

    [Fact]
    public async Task 技能空实现_读取为空且计数为零()
    {
        var store = new NullAiAgentSkillStore();

        Assert.Empty(await store.GetBindingsAsync(1));
        Assert.Empty(await store.GetBindingsByVersionsAsync([1, 2]));
        Assert.Equal(0, await store.CountActiveReferencesAsync(1));
        Assert.Empty(await store.ListReferencesAsync(1));
        Assert.Empty(await store.ListReferencesBySkillVersionIdsAsync([1, 2]));
        Assert.Empty(await store.ListActiveReferencesBySkillVersionIdsAsync([1, 2]));

        await store.EnsureSchemaAsync();
        await store.ReplaceRefsAsync(1, [1, 2]);
        await store.CopyRefsAsync(1, 2);
    }

    [Fact]
    public async Task 知识库授权空实现_必须失败场景抛业务异常()
    {
        var authorizer = new NullAiKnowledgeBindingAuthorizer();

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => authorizer.EnsureCanBindAsync([900], CancellationToken.None));
        Assert.Contains("知识库模块未启用", exception.Message, StringComparison.Ordinal);
    }
}
