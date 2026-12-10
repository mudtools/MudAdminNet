using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

namespace MudAdmin.UnitTests;

/// <summary>PRD-23 §3.5：技能包启停/删除用例（状态口径、引用保护、并发冲突）。</summary>
public sealed class SysAiSkillPackageCommandTests
{
    private static SysAiSkillPackage CreateEntity(long id = 1, string status = "0")
        => new()
        {
            Id = id,
            Name = $"skill-{id}",
            Version = 1,
            Description = "描述",
            SkillMd = "正文",
            Status = status
        };

    [Fact]
    public async Task 非法状态直接拒绝且不读取数据()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(repository);

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new SetAiSkillPackageStatusCommand([1], "deleted"), default).AsTask());

        Assert.Contains("只能是启用或停用", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().GetForUpdateAsync(default, default);
    }

    [Fact]
    public async Task 启停写库失败时抛并发冲突()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(CreateEntity()));
        repository.UpdateAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(repository);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(new SetAiSkillPackageStatusCommand([1], "1"), default).AsTask());
    }

    [Fact]
    public async Task 被智能体引用的技能包禁止删除()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.HasReferencesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(true);
        var handler = new SysAiSkillPackageHandlers.DeleteHandler(repository, skillStore);

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiSkillPackageCommand([7]), default).AsTask());

        Assert.Contains("已被智能体引用", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().DeleteAsync(default, default);
    }

    [Fact]
    public async Task 无引用时按ID去重删除且不误报不存在()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.HasReferencesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(false);
        repository.DeleteAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(1);
        var handler = new SysAiSkillPackageHandlers.DeleteHandler(repository, skillStore);

        await handler.Handle(new DeleteAiSkillPackageCommand([7, 7]), default);

        await repository.Received(1).DeleteAsync(7, Arg.Any<CancellationToken>());
    }
}
