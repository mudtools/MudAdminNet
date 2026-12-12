using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>PRD-26 §3.5：技能包启停/删除用例（作用域、状态口径、引用保护、启用放行、逻辑删除 + 回收宽限期）。</summary>
public sealed class SysAiSkillPackageCommandTests
{
    private static SysAiSkillPackage CreateEntity(long id = 1, string status = "0", string? name = null,
        int version = 1)
        => new()
        {
            Id = id,
            Name = name ?? $"skill-{id}",
            Version = version,
            Description = "描述",
            SkillMd = "正文",
            Status = status
        };

    private static IEnumerable<SysAiSkillPackage> Versions(string name, params long[] ids) =>
        ids.Select(id => CreateEntity(id, name: name, version: (int)id));

    /// <summary>命令层统一要求 Ai:Skill 已启用，用例显式打开开关。</summary>
    private static IOptionsMonitor<AiOptions> EnabledOptions()
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions { Skill = new AiSkillOptions { Enabled = true } });
        return monitor;
    }

    private static IAiAgentSkillStore NoReferences()
    {
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListReferencesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([]));
        skillStore.ListReferencesBySkillIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([]));
        return skillStore;
    }

    [Fact]
    public async Task 非法状态直接拒绝且不读取数据()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(
            repository, NoReferences(), EnabledOptions(), Substitute.For<IAiSkillPackageCatalog>());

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
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(
            repository, NoReferences(), EnabledOptions(), Substitute.For<IAiSkillPackageCatalog>());

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            handler.Handle(new SetAiSkillPackageStatusCommand([1], "1", AiSkillScopes.Version), default).AsTask());
    }

    [Fact]
    public async Task 被智能体引用的技能包禁止删除()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListReferencesBySkillIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>
           ([
                new(9, "客服助手", 3, "1"),
            ]));
        var handler = new SysAiSkillPackageHandlers.DeleteHandler(
            repository, skillStore, EnabledOptions(), TimeProvider.System, Substitute.For<IAiSkillPackageCatalog>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiSkillPackageCommand([7], AiSkillScopes.Version), default).AsTask());

        Assert.Contains("已被 1 个智能体版本引用", exception.Message, StringComparison.Ordinal);
        Assert.Contains("客服助手", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().SoftDeleteAsync(
            Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>());
    }

    /// <summary>PRD-26 §M3：开关校验收敛在命令层，未启用时上传直接拒绝且不解析 ZIP。</summary>
    [Fact]
    public async Task 功能未启用时拒绝上传()
    {
        var disabledOptions = Substitute.For<IOptionsMonitor<AiOptions>>();
        disabledOptions.CurrentValue.Returns(new AiOptions { Skill = new AiSkillOptions { Enabled = false } });
        var handler = new SysAiSkillPackageHandlers.UploadHandler(
            Substitute.For<ISysAiSkillPackageRepository>(),
            Substitute.For<IOssProviderResolver>(),
            Substitute.For<ISysOssRepository>(),
            Substitute.For<ICurrentUser>(),
            Substitute.For<IOptions<OssOptions>>(),
            disabledOptions,
            TimeProvider.System,
            NullLogger<SysAiSkillPackageHandlers.UploadHandler>.Instance,
            Substitute.For<IAiSkillPackageCatalog>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new UploadAiSkillPackageCommand("skill.zip", "application/zip", [1, 2, 3], null), default).AsTask());

        Assert.Contains("未启用", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 无引用时按ID去重删除并落逻辑删除标记()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(CreateEntity(7)));
        repository.SoftDeleteAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>())
            .Returns(1);
        var handler = new SysAiSkillPackageHandlers.DeleteHandler(
            repository, NoReferences(), EnabledOptions(), TimeProvider.System, Substitute.For<IAiSkillPackageCatalog>());

        await handler.Handle(new DeleteAiSkillPackageCommand([7, 7], AiSkillScopes.Version), default);

        await repository.Received(1).SoftDeleteAsync(
            Arg.Is<SysAiSkillPackage>(entity => entity.Id == 7 && entity.DelFlag == "1"
                && entity.DeleteTime.HasValue),
            Arg.Any<CancellationToken>());
    }

    // -------------------------------------------------------------- 整包作用域（P1-2）

    [Fact]
    public async Task 整包停用命中旧版本引用被拒且不写库()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(CreateEntity(1, name: "shared", version: 2)));
        repository.ListVersionsByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillPackage>>(Versions("shared", 2, 1).ToList()));
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListReferencesBySkillIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([new(9, "客服助手", 1, "1")]));
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(
            repository, skillStore, EnabledOptions(), Substitute.For<IAiSkillPackageCatalog>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new SetAiSkillPackageStatusCommand([1], "1"), default).AsTask());

        Assert.Contains("已被 1 个智能体版本引用", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().UpdateAsync(
            Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 整包停用级联所有版本行()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(CreateEntity(1, name: "shared", version: 2)));
        repository.ListVersionsByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillPackage>>(Versions("shared", 2, 1).ToList()));
        repository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<SysAiSkillPackage?>(
                CreateEntity(call.Arg<long>(), name: "shared", version: (int)call.Arg<long>())));
        repository.UpdateAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>()).Returns(true);
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(
            repository, NoReferences(), EnabledOptions(), Substitute.For<IAiSkillPackageCatalog>());

        await handler.Handle(new SetAiSkillPackageStatusCommand([1], "1"), default);

        await repository.Received(2).UpdateAsync(
            Arg.Is<SysAiSkillPackage>(entity => entity.Status == SystemConstants.Disable),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 整包启用被引用的旧版本仍放行且不查引用()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(CreateEntity(1, status: "1", name: "shared", version: 2)));
        repository.ListVersionsByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillPackage>>(
                Versions("shared", 2, 1).Select(v => { v.Disable(); return v; }).ToList()));
        repository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<SysAiSkillPackage?>(CreateEntity(call.Arg<long>(), status: "1",
                name: "shared", version: (int)call.Arg<long>())));
        repository.UpdateAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>()).Returns(true);
        var skillStore = NoReferences();
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(
            repository, skillStore, EnabledOptions(), Substitute.For<IAiSkillPackageCatalog>());

        await handler.Handle(new SetAiSkillPackageStatusCommand([1], "0"), default);

        // 启用放行：即便（假设）有引用也不应查询引用表阻断
        await skillStore.DidNotReceive().ListReferencesBySkillIdsAsync(
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        await repository.Received(2).UpdateAsync(
            Arg.Is<SysAiSkillPackage>(entity => entity.Status == SystemConstants.Normal),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 版本停用仅影响单版本()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(CreateEntity(1, name: "shared", version: 2)));
        repository.UpdateAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>()).Returns(true);
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListReferencesBySkillIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([]));
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(
            repository, skillStore, EnabledOptions(), Substitute.For<IAiSkillPackageCatalog>());

        await handler.Handle(new SetAiSkillPackageStatusCommand([1], "1", AiSkillScopes.Version), default);

        await repository.Received(1).UpdateAsync(
            Arg.Is<SysAiSkillPackage>(entity => entity.Id == 1 && entity.Status == SystemConstants.Disable),
            Arg.Any<CancellationToken>());
        await repository.DidNotReceive().ListVersionsByNameAsync(
            Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 整包删除命中旧版本引用被拒且不写库()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(CreateEntity(1, name: "shared", version: 2)));
        repository.ListVersionsByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillPackage>>(Versions("shared", 2, 1).ToList()));
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListReferencesBySkillIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([new(9, "客服助手", 1, "1")]));
        var handler = new SysAiSkillPackageHandlers.DeleteHandler(
            repository, skillStore, EnabledOptions(), TimeProvider.System, Substitute.For<IAiSkillPackageCatalog>());

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiSkillPackageCommand([1]), default).AsTask());

        await repository.DidNotReceiveWithAnyArgs().SoftDeleteAsync(
            Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 版本启用被引用时仍放行且不查引用()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillPackage?>(CreateEntity(1, status: "1", name: "shared", version: 2)));
        repository.UpdateAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>()).Returns(true);
        var skillStore = NoReferences();
        var handler = new SysAiSkillPackageHandlers.SetStatusHandler(
            repository, skillStore, EnabledOptions(), Substitute.For<IAiSkillPackageCatalog>());

        await handler.Handle(new SetAiSkillPackageStatusCommand([1], "0", AiSkillScopes.Version), default);

        // 启用放行：即便被引用也不查引用表阻断
        await skillStore.DidNotReceive().ListReferencesBySkillIdsAsync(
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        await repository.Received(1).UpdateAsync(
            Arg.Is<SysAiSkillPackage>(entity => entity.Id == 1 && entity.Status == SystemConstants.Normal),
            Arg.Any<CancellationToken>());
    }
}
