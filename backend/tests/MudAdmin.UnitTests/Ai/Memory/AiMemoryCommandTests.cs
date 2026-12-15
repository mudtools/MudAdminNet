using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Memory;

/// <summary>
/// 记忆写命令（docs/需求说明-05-AI.md FR-1）：
/// 近似重复更新、条数上限、Embedding 尽力而为、越权与不存在同语义。
/// </summary>
public sealed class AiMemoryCommandTests
{
    private const long UserId = 9;

    private static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static IOptionsMonitor<AiOptions> BuildOptions(int maxItems = 500, int maxContentChars = 2_000)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions
        {
            Memory = new AiMemoryOptions
            {
                Enabled = true,
                MaxItemsPerUser = maxItems,
                MaxContentChars = maxContentChars
            }
        });
        return monitor;
    }

    private static ICurrentUser BuildUser(long? userId = UserId)
    {
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(userId);
        return user;
    }

    private static IAiMemoryVectorSync VectorSync() => Substitute.For<IAiMemoryVectorSync>();

    [Fact]
    public async Task 同一用户同类型同关键词应更新而非新增()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        var existing = SysAiAgentMemory.Create(UserId, null, "fact", "旧内容", "风格", 3, null, Now);
        typeof(SysAiAgentMemory).GetProperty(nameof(SysAiAgentMemory.Id))!.SetValue(existing, 123L);
        store.FindDuplicateAsync(UserId, 7L, "fact", "风格", Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(existing);
        var embedding = Substitute.For<IAiMemoryEmbeddingProvider>();
        embedding.TryEmbedAsync("新内容", Arg.Any<CancellationToken>(), Arg.Any<AiUsageContext?>())
            .Returns("[0.1,0.2]");

        var handler = new CreateAiMemoryCommandHandler(store, embedding, VectorSync(), BuildOptions(), BuildUser(),
            TimeProvider.System);
        var result = await handler.Handle(new CreateAiMemoryCommand(
            new AiMemoryCreateRequest("fact", " 新内容 ", "风格", 8, null, 7)), CancellationToken.None);

        Assert.Equal(123, result.Id);
        Assert.True(result.Merged);
        // 去重必须携带智能体归属，否则跨智能体的同关键词记忆会被互相合并
        await store.Received(1).FindDuplicateAsync(UserId, 7L, "fact", "风格",
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        Assert.Equal("新内容", existing.Content);
        Assert.Equal(8, existing.Importance);
        Assert.Equal("[0.1,0.2]", existing.Embedding);
        await store.Received(1).UpdateAsync(existing, Arg.Any<CancellationToken>());
        await store.DidNotReceive().AddAsync(Arg.Any<SysAiAgentMemory>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 达到条数上限时应拒绝新增()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.FindDuplicateAsync(UserId, Arg.Any<long?>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns((SysAiAgentMemory?)null);
        store.CountActiveAsync(UserId, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(2);
        var embedding = Substitute.For<IAiMemoryEmbeddingProvider>();
        embedding.TryEmbedAsync(Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<AiUsageContext?>())
            .Returns((string?)null);

        var handler = new CreateAiMemoryCommandHandler(store, embedding, VectorSync(),
            BuildOptions(maxItems: 2), BuildUser(), TimeProvider.System);

        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new CreateAiMemoryCommand(new AiMemoryCreateRequest("fact", "内容", null, null, null, null)),
            CancellationToken.None).AsTask());
        await store.DidNotReceive().AddAsync(Arg.Any<SysAiAgentMemory>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 正文超过部署上限应拒绝()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        var embedding = Substitute.For<IAiMemoryEmbeddingProvider>();
        var handler = new CreateAiMemoryCommandHandler(store, embedding, VectorSync(),
            BuildOptions(maxContentChars: 4), BuildUser(), TimeProvider.System);

        await Assert.ThrowsAsync<DomainException>(() => handler.Handle(
            new CreateAiMemoryCommand(new AiMemoryCreateRequest("fact", "超过四个字", null, null, null, null)),
            CancellationToken.None).AsTask());
        await store.DidNotReceive().AddAsync(Arg.Any<SysAiAgentMemory>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Embedding失败仍应保存记忆()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.FindDuplicateAsync(UserId, Arg.Any<long?>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns((SysAiAgentMemory?)null);
        store.CountActiveAsync(UserId, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(0);
        var embedding = Substitute.For<IAiMemoryEmbeddingProvider>();
        embedding.TryEmbedAsync(Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<AiUsageContext?>())
            .Returns((string?)null);

        var handler = new CreateAiMemoryCommandHandler(store, embedding, VectorSync(), BuildOptions(), BuildUser(),
            TimeProvider.System);
        await handler.Handle(new CreateAiMemoryCommand(
            new AiMemoryCreateRequest("preference", "回答先给结论", null, null, null, null)),
            CancellationToken.None);

        await store.Received(1).AddAsync(
            Arg.Is<SysAiAgentMemory>(memory => memory.UserId == UserId && memory.Embedding == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 未登录应拒绝写入与更正()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        var embedding = Substitute.For<IAiMemoryEmbeddingProvider>();
        var create = new CreateAiMemoryCommandHandler(store, embedding, VectorSync(), BuildOptions(), BuildUser(null),
            TimeProvider.System);
        var update = new UpdateAiMemoryCommandHandler(store, embedding, VectorSync(), BuildOptions(), BuildUser(null),
            TimeProvider.System);

        await Assert.ThrowsAsync<NotLoginException>(() => create.Handle(
            new CreateAiMemoryCommand(new AiMemoryCreateRequest("fact", "内容", null, null, null, null)),
            CancellationToken.None).AsTask());
        await Assert.ThrowsAsync<NotLoginException>(() => update.Handle(
            new UpdateAiMemoryCommand(1, new AiMemoryUpdateRequest("内容", null, null, null)),
            CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 更正越权记忆应返回false且不写入()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.FindAsync(UserId, 1, Arg.Any<CancellationToken>()).Returns((SysAiAgentMemory?)null);
        var handler = new UpdateAiMemoryCommandHandler(store, Substitute.For<IAiMemoryEmbeddingProvider>(),
            VectorSync(), BuildOptions(), BuildUser(), TimeProvider.System);

        Assert.False(await handler.Handle(
            new UpdateAiMemoryCommand(1, new AiMemoryUpdateRequest("新内容", null, null, null)),
            CancellationToken.None));
        await store.DidNotReceive().UpdateAsync(Arg.Any<SysAiAgentMemory>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除应透传用户归属结果()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.DeleteAsync(UserId, 5, Arg.Any<CancellationToken>()).Returns(false);
        var handler = new DeleteAiMemoryCommandHandler(store, VectorSync(), BuildUser());

        Assert.False(await handler.Handle(new DeleteAiMemoryCommand(5), CancellationToken.None));
    }

    [Fact]
    public async Task 新增非重复记忆应返回Merged为false()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.FindDuplicateAsync(UserId, Arg.Any<long?>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns((SysAiAgentMemory?)null);
        store.CountActiveAsync(UserId, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(0);
        var embedding = Substitute.For<IAiMemoryEmbeddingProvider>();
        embedding.TryEmbedAsync(Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<AiUsageContext?>())
            .Returns((string?)null);
        var handler = new CreateAiMemoryCommandHandler(store, embedding, VectorSync(), BuildOptions(), BuildUser(),
            TimeProvider.System);

        var result = await handler.Handle(new CreateAiMemoryCommand(
            new AiMemoryCreateRequest("fact", "全新内容", "关键词", 5, null, null)), CancellationToken.None);

        Assert.False(result.Merged);
        await store.Received(1).AddAsync(Arg.Any<SysAiAgentMemory>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增成功后应入队向量同步()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.FindDuplicateAsync(UserId, Arg.Any<long?>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns((SysAiAgentMemory?)null);
        store.CountActiveAsync(UserId, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(0);
        var embedding = Substitute.For<IAiMemoryEmbeddingProvider>();
        embedding.TryEmbedAsync("全新内容", Arg.Any<CancellationToken>(), Arg.Any<AiUsageContext?>())
            .Returns("[0.1,0.2]");
        var sync = VectorSync();
        var handler = new CreateAiMemoryCommandHandler(store, embedding, sync, BuildOptions(), BuildUser(),
            TimeProvider.System);

        await handler.Handle(new CreateAiMemoryCommand(
            new AiMemoryCreateRequest("fact", "全新内容", "关键词", 5, null, null)), CancellationToken.None);

        sync.Received(1).ScheduleUpsert(Arg.Any<long>(), UserId, null, "[0.1,0.2]");
    }

    [Fact]
    public async Task 删除成功后应入队向量删除()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        store.DeleteAsync(UserId, 5, Arg.Any<CancellationToken>()).Returns(true);
        var sync = VectorSync();
        var handler = new DeleteAiMemoryCommandHandler(store, sync, BuildUser());

        Assert.True(await handler.Handle(new DeleteAiMemoryCommand(5), CancellationToken.None));
        sync.Received(1).ScheduleDelete(5);
    }

    [Fact]
    public async Task 批量删除应透传用户归属与删除条数()
    {
        var store = Substitute.For<IAiAgentMemoryStore>();
        // 请求 3、4，但只有 3 属于本人：返回值必须只含 3，否则会把他人的向量点一起删掉
        store.DeleteManyAsync(UserId, Arg.Any<IReadOnlyList<long>>(), Arg.Any<CancellationToken>())
            .Returns(new List<long> { 3 });
        var sync = VectorSync();
        var handler = new DeleteAiMemoriesCommandHandler(store, sync, BuildUser());

        var deleted = await handler.Handle(new DeleteAiMemoriesCommand(new List<long> { 3, 4 }),
            CancellationToken.None);

        Assert.Equal(1, deleted);
        await store.Received(1).DeleteManyAsync(UserId,
            Arg.Is<IReadOnlyList<long>>(ids => ids.Count == 2 && ids.Contains(3) && ids.Contains(4)),
            Arg.Any<CancellationToken>());
        sync.Received(1).ScheduleDelete(3);
        sync.DidNotReceive().ScheduleDelete(4);
    }
}
