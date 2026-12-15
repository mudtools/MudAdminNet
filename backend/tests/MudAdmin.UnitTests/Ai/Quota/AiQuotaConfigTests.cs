using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Quota;

/// <summary>
/// 额度配置用例层不变量：写命令的四类校验（目标存在、模型为对话模型、至少一个维度 &gt; 0、同目标同模型唯一）。
/// </summary>
public sealed class AiQuotaConfigTests
{
    private const string ChatModel = "deepseek-chat";

    [Fact]
    public void 新增用户额度成功并失效解析缓存()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new CreateAiQuotaCommandHandler(repository, ModelRepository(), resolver,
            Directory(userEnabled: true));

        var id = handler.Handle(new CreateAiQuotaCommand(Bo(targetType: "User", targetId: 7)), default).AsTask()
            .GetAwaiter().GetResult();

        Assert.True(id is long);
        repository.Received(1).AddAsync(Arg.Is<SysAiQuota>(q => q.TargetId == 7 && q.ModelKey == ChatModel),
            Arg.Any<CancellationToken>());
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 同目标同模型重复配置被拒绝且不落库()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        repository.ExistsAsync("User", 7, ChatModel, null, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new CreateAiQuotaCommandHandler(repository, ModelRepository(),
            Substitute.For<IAiQuotaResolver>(), Directory(userEnabled: true));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaCommand(Bo(targetType: "User", targetId: 7)), default).AsTask());

        Assert.Contains("已配置额度", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().AddAsync(Arg.Any<SysAiQuota>(), default);
    }

    [Fact]
    public async Task 不存在的用户目标被拒绝()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        var handler = new CreateAiQuotaCommandHandler(repository, ModelRepository(),
            Substitute.For<IAiQuotaResolver>(), Directory(userEnabled: false));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaCommand(Bo(targetType: "User", targetId: 7)), default).AsTask());

        Assert.Contains("不存在或已停用", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().AddAsync(Arg.Any<SysAiQuota>(), default);
    }

    [Fact]
    public async Task 不存在的部门目标被拒绝()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        var handler = new CreateAiQuotaCommandHandler(repository, ModelRepository(),
            Substitute.For<IAiQuotaResolver>(), Directory(deptEnabled: false));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaCommand(Bo(targetType: "Dept", targetId: 10)), default).AsTask());

        Assert.Contains("不存在或已停用", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().AddAsync(Arg.Any<SysAiQuota>(), default);
    }

    [Fact]
    public async Task 非对话模型不可配置额度()
    {
        var modelRepository = Substitute.For<ISysAiModelRepository>();
        modelRepository.GetByKeyAsync(ChatModel, Arg.Any<CancellationToken>())
            .Returns(new SysAiModel { ModelKey = ChatModel, ModelType = AiModelTypes.Embedding });
        var repository = Substitute.For<ISysAiQuotaRepository>();
        var handler = new CreateAiQuotaCommandHandler(repository, modelRepository,
            Substitute.For<IAiQuotaResolver>(), Directory(userEnabled: true));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaCommand(Bo(targetType: "User", targetId: 7)), default).AsTask());

        Assert.Contains("不是对话模型", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().AddAsync(Arg.Any<SysAiQuota>(), default);
    }

    [Fact]
    public async Task 通配模型无需查模型表即可保存()
    {
        var modelRepository = Substitute.For<ISysAiModelRepository>();
        var repository = Substitute.For<ISysAiQuotaRepository>();
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new CreateAiQuotaCommandHandler(repository, modelRepository, resolver,
            Directory(userEnabled: true));

        await handler.Handle(new CreateAiQuotaCommand(Bo(targetType: "User", targetId: 7, modelKey: null)),
            default).AsTask();

        await modelRepository.DidNotReceiveWithAnyArgs().GetByKeyAsync(Arg.Any<string>(), default);
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 双上限同时为0被拒绝()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        var handler = new CreateAiQuotaCommandHandler(repository, ModelRepository(),
            Substitute.For<IAiQuotaResolver>(), Directory(userEnabled: true));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(
                new CreateAiQuotaCommand(Bo(targetType: "User", targetId: 7, callLimit: 0, tokenLimit: 0)),
                default).AsTask());

        Assert.Contains("不能同时为 0", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().AddAsync(Arg.Any<SysAiQuota>(), default);
    }

    [Fact]
    public async Task 修改时按新组合校验唯一性并失效缓存()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        repository.GetAsync(1, Arg.Any<CancellationToken>()).Returns(new SysAiQuota
        {
            Id = 1,
            TargetType = "User",
            TargetId = 7,
            ModelKey = ChatModel,
            DailyCallLimit = 10,
            DailyTokenLimit = 100
        });
        repository.ExistsAsync("Dept", 10, "", 1L, Arg.Any<CancellationToken>()).Returns(true);
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new UpdateAiQuotaCommandHandler(repository, ModelRepository(), resolver,
            Directory(deptEnabled: true));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new UpdateAiQuotaCommand(Bo(id: 1, targetType: "Dept", targetId: 10, modelKey: null)),
                default).AsTask());

        Assert.Contains("已配置额度", exception.Message, StringComparison.Ordinal);
        resolver.DidNotReceiveWithAnyArgs().Invalidate();
    }

    [Fact]
    public async Task 修改成功且命中其它组合时排除自身()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        repository.GetAsync(1, Arg.Any<CancellationToken>()).Returns(new SysAiQuota
        {
            Id = 1,
            TargetType = "User",
            TargetId = 7,
            ModelKey = ChatModel,
            DailyCallLimit = 10,
            DailyTokenLimit = 100
        });
        repository.UpdateAsync(Arg.Any<SysAiQuota>(), Arg.Any<CancellationToken>()).Returns(true);
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new UpdateAiQuotaCommandHandler(repository, ModelRepository(), resolver,
            Directory(userEnabled: true));

        await handler.Handle(new UpdateAiQuotaCommand(Bo(id: 1, targetType: "User", targetId: 7)), default)
            .AsTask();

        await repository.Received(1).ExistsAsync("User", 7, ChatModel, 1L, Arg.Any<CancellationToken>());
        await repository.Received(1).UpdateAsync(Arg.Any<SysAiQuota>(), Arg.Any<CancellationToken>());
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 修改不存在主键直接拒绝()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        repository.GetAsync(9, Arg.Any<CancellationToken>()).Returns((SysAiQuota?)null);
        var handler = new UpdateAiQuotaCommandHandler(repository, ModelRepository(),
            Substitute.For<IAiQuotaResolver>(), Directory(userEnabled: true));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new UpdateAiQuotaCommand(Bo(id: 9, targetType: "User", targetId: 7)), default).AsTask());

        Assert.Contains("不存在", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 删除批量配置只失效一次()
    {
        var repository = Substitute.For<ISysAiQuotaRepository>();
        repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(2);
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new DeleteAiQuotaCommandHandler(repository, resolver);

        await handler.Handle(new DeleteAiQuotaCommand([1, 2]), default).AsTask();

        await repository.Received(1).DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
        resolver.Received(1).Invalidate();
    }

    private static AiQuotaBo Bo(long? id = null, string targetType = "User", long targetId = 7,
        string? modelKey = ChatModel, int callLimit = 10, int tokenLimit = 100)
        => new()
        {
            Id = id,
            TargetType = targetType,
            TargetId = targetId,
            ModelKey = modelKey,
            DailyCallLimit = callLimit,
            DailyTokenLimit = tokenLimit,
            Remark = "测试"
        };

    /// <summary>模型端口：仅具体模型键会被查询，返回一个启用的对话模型。</summary>
    private static ISysAiModelRepository ModelRepository()
    {
        var repository = Substitute.For<ISysAiModelRepository>();
        repository.GetByKeyAsync(ChatModel, Arg.Any<CancellationToken>())
            .Returns(new SysAiModel { ModelKey = ChatModel, ModelType = AiModelTypes.Chat });
        return repository;
    }

    private static ISystemDirectory Directory(bool userEnabled = true, bool deptEnabled = true)
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>(userEnabled ? [7] : []));
        directory.GetEnabledDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>(deptEnabled ? [10] : []));
        return directory;
    }
}
