using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Quota;

/// <summary>
/// 额度写用例的不变量：策略（名称唯一、双 0 拒绝、被引用不可删）与
/// 绑定（主体存在且启用、模型为对话模型、同主体同模型唯一、批量冲突策略、只换策略）。
/// </summary>
public sealed class AiQuotaConfigTests
{
    private const string ChatModel = "deepseek-chat";

    [Fact]
    public async Task 新增策略成功并失效解析缓存()
    {
        var repository = Substitute.For<ISysAiQuotaPolicyRepository>();
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new CreateAiQuotaPolicyCommandHandler(repository, resolver);

        await handler.Handle(new CreateAiQuotaPolicyCommand(PolicyBo()), default);

        await repository.Received(1).AddAsync(
            Arg.Is<SysAiQuotaPolicy>(policy => policy.Name == "标准" && policy.DailyCallLimit == 10),
            Arg.Any<CancellationToken>());
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 策略名称重复被拒绝且不落库()
    {
        var repository = Substitute.For<ISysAiQuotaPolicyRepository>();
        repository.ExistsByNameAsync("标准", null, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new CreateAiQuotaPolicyCommandHandler(repository, Substitute.For<IAiQuotaResolver>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaPolicyCommand(PolicyBo()), default).AsTask());

        Assert.Contains("策略名称已存在", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().AddAsync(Arg.Any<SysAiQuotaPolicy>(), default);
    }

    [Fact]
    public async Task 策略双上限同时为0被拒绝()
    {
        var repository = Substitute.For<ISysAiQuotaPolicyRepository>();
        var handler = new CreateAiQuotaPolicyCommandHandler(repository, Substitute.For<IAiQuotaResolver>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaPolicyCommand(PolicyBo(callLimit: 0, tokenLimit: 0)), default)
                .AsTask());

        Assert.Contains("不能同时为 0", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 修改策略时排除自身并失效缓存()
    {
        var repository = Substitute.For<ISysAiQuotaPolicyRepository>();
        repository.GetAsync(1, Arg.Any<CancellationToken>()).Returns(new SysAiQuotaPolicy
        {
            Id = 1,
            Name = "标准",
            DailyCallLimit = 10,
            DailyTokenLimit = 100
        });
        repository.UpdateAsync(Arg.Any<SysAiQuotaPolicy>(), Arg.Any<CancellationToken>()).Returns(true);
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new UpdateAiQuotaPolicyCommandHandler(repository, resolver);

        await handler.Handle(new UpdateAiQuotaPolicyCommand(PolicyBo(id: 1, callLimit: 20)), default);

        await repository.Received(1).ExistsByNameAsync("标准", 1, Arg.Any<CancellationToken>());
        await repository.Received(1).UpdateAsync(Arg.Any<SysAiQuotaPolicy>(), Arg.Any<CancellationToken>());
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 删除被引用策略时提示引用数量()
    {
        var repository = Substitute.For<ISysAiQuotaPolicyRepository>();
        repository.GetAsync(1, Arg.Any<CancellationToken>())
            .Returns(new SysAiQuotaPolicy { Id = 1, Name = "标准", DailyCallLimit = 10 });
        var assignmentRepository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        assignmentRepository.CountByPolicyIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<long, int>>(new Dictionary<long, int> { [1] = 3 }));
        var handler = new DeleteAiQuotaPolicyCommandHandler(repository, assignmentRepository,
            Substitute.For<IAiQuotaResolver>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiQuotaPolicyCommand([1]), default).AsTask());

        Assert.Contains("已被 3 个绑定引用", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), default);
    }

    [Fact]
    public async Task 删除无引用策略成功并失效缓存()
    {
        var repository = Substitute.For<ISysAiQuotaPolicyRepository>();
        var assignmentRepository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        assignmentRepository.CountByPolicyIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<long, int>>(new Dictionary<long, int>()));
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new DeleteAiQuotaPolicyCommandHandler(repository, assignmentRepository, resolver);

        await handler.Handle(new DeleteAiQuotaPolicyCommand([1, 2]), default);

        await repository.Received(1).DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 新增绑定成功并失效解析缓存()
    {
        var repository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        var policyRepository = PolicyRepository();
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new CreateAiQuotaAssignmentCommandHandler(repository, policyRepository, ModelRepository(),
            resolver, Directory(userEnabled: true));

        var id = await handler.Handle(
            new CreateAiQuotaAssignmentCommand(AssignmentBo("User", 7)), default);

        Assert.True(id is long);
        await repository.Received(1).AddAsync(
            Arg.Is<SysAiQuotaAssignment>(assignment => assignment.SubjectId == 7 && assignment.ModelKey == ChatModel),
            Arg.Any<CancellationToken>());
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 同主体同模型重复绑定被拒绝()
    {
        var repository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        repository.ExistsAsync("Role", 300, ChatModel, null, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new CreateAiQuotaAssignmentCommandHandler(repository, PolicyRepository(), ModelRepository(),
            Substitute.For<IAiQuotaResolver>(), Directory(roleEnabled: true));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaAssignmentCommand(AssignmentBo("Role", 300)), default).AsTask());

        Assert.Contains("已绑定额度策略", exception.Message, StringComparison.Ordinal);
        await repository.DidNotReceiveWithAnyArgs().AddAsync(Arg.Any<SysAiQuotaAssignment>(), default);
    }

    [Fact]
    public async Task 停用主体被拒绝()
    {
        var repository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        var handler = new CreateAiQuotaAssignmentCommandHandler(repository, PolicyRepository(), ModelRepository(),
            Substitute.For<IAiQuotaResolver>(), Directory(roleEnabled: false));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaAssignmentCommand(AssignmentBo("Role", 300)), default).AsTask());

        Assert.Contains("不存在或已停用", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 非对话模型不可绑定额度()
    {
        var modelRepository = Substitute.For<ISysAiModelRepository>();
        modelRepository.GetByKeyAsync(ChatModel, Arg.Any<CancellationToken>())
            .Returns(new SysAiModel { ModelKey = ChatModel, ModelType = AiModelTypes.Embedding });
        var handler = new CreateAiQuotaAssignmentCommandHandler(
            Substitute.For<ISysAiQuotaAssignmentRepository>(), PolicyRepository(), modelRepository,
            Substitute.For<IAiQuotaResolver>(), Directory(userEnabled: true));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaAssignmentCommand(AssignmentBo("User", 7)), default).AsTask());

        Assert.Contains("不是对话模型", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 全局默认主体ID非0被拒绝()
    {
        var handler = new CreateAiQuotaAssignmentCommandHandler(
            Substitute.For<ISysAiQuotaAssignmentRepository>(), PolicyRepository(), ModelRepository(),
            Substitute.For<IAiQuotaResolver>(), Directory());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiQuotaAssignmentCommand(AssignmentBo("Global", 5)), default).AsTask());

        Assert.Contains("全局默认主体的 ID 必须为 0", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 通配模型无需查模型表即可保存()
    {
        var modelRepository = Substitute.For<ISysAiModelRepository>();
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new CreateAiQuotaAssignmentCommandHandler(
            Substitute.For<ISysAiQuotaAssignmentRepository>(), PolicyRepository(), modelRepository, resolver,
            Directory(userEnabled: true));

        await handler.Handle(new CreateAiQuotaAssignmentCommand(AssignmentBo("User", 7, modelKey: null)), default);

        await modelRepository.DidNotReceiveWithAnyArgs().GetByKeyAsync(Arg.Any<string>(), default);
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 批量绑定默认跳过已存在的主体()
    {
        var repository = BatchRepository();
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = BatchHandler(repository, resolver);

        var result = await handler.Handle(new BatchAiQuotaAssignmentCommand(BatchBo(onConflict: null)), default);

        Assert.Equal(1, result.Created);
        Assert.Equal(2, result.Skipped);
        Assert.Equal(0, result.Overwritten);
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 批量绑定覆盖时返回覆盖计数()
    {
        var repository = BatchRepository();
        var handler = BatchHandler(repository, Substitute.For<IAiQuotaResolver>());

        var result = await handler.Handle(new BatchAiQuotaAssignmentCommand(BatchBo("overwrite")), default);

        Assert.Equal(1, result.Created);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(1, result.Overwritten);
        await repository.Received(1).UpdateAsync(Arg.Any<SysAiQuotaAssignment>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 全局默认不支持批量绑定()
    {
        var handler = BatchHandler(BatchRepository(), Substitute.For<IAiQuotaResolver>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new BatchAiQuotaAssignmentCommand(BatchBo(subjectType: "Global")), default).AsTask());

        Assert.Contains("全局默认不支持批量绑定", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 修改绑定只换策略并失效缓存()
    {
        var repository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        var assignment = SysAiQuotaAssignment.Create(9, "User", 7, ChatModel);
        assignment.Id = 1;
        repository.GetAsync(1, Arg.Any<CancellationToken>()).Returns(assignment);
        repository.UpdateAsync(Arg.Any<SysAiQuotaAssignment>(), Arg.Any<CancellationToken>()).Returns(true);
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new UpdateAiQuotaAssignmentCommandHandler(repository, PolicyRepository(), resolver);

        await handler.Handle(new UpdateAiQuotaAssignmentCommand(new AiQuotaAssignmentUpdateBo
        {
            Id = 1,
            PolicyId = 9
        }), default);

        Assert.Equal(9, assignment.PolicyId);
        Assert.Equal("User", assignment.SubjectType);
        Assert.Equal(ChatModel, assignment.ModelKey);
        resolver.Received(1).Invalidate();
    }

    [Fact]
    public async Task 修改不存在的绑定直接拒绝()
    {
        var repository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        repository.GetAsync(9, Arg.Any<CancellationToken>()).Returns((SysAiQuotaAssignment?)null);
        var handler = new UpdateAiQuotaAssignmentCommandHandler(repository, PolicyRepository(),
            Substitute.For<IAiQuotaResolver>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new UpdateAiQuotaAssignmentCommand(new AiQuotaAssignmentUpdateBo
            {
                Id = 9,
                PolicyId = 9
            }), default).AsTask());

        Assert.Contains("不存在", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 批量解绑只失效一次()
    {
        var repository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        var resolver = Substitute.For<IAiQuotaResolver>();
        var handler = new DeleteAiQuotaAssignmentCommandHandler(repository, resolver);

        await handler.Handle(new DeleteAiQuotaAssignmentCommand([1, 2]), default);

        await repository.Received(1).DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
        resolver.Received(1).Invalidate();
    }

    private static AiQuotaPolicyBo PolicyBo(long? id = null, int callLimit = 10, int tokenLimit = 100)
        => new()
        {
            Id = id,
            Name = "标准",
            DailyCallLimit = callLimit,
            DailyTokenLimit = tokenLimit,
            Remark = "测试"
        };

    private static AiQuotaAssignmentBo AssignmentBo(string subjectType, long subjectId,
        string? modelKey = ChatModel)
        => new()
        {
            PolicyId = 9,
            SubjectType = subjectType,
            SubjectId = subjectId,
            ModelKey = modelKey
        };

    private static AiQuotaAssignmentBatchBo BatchBo(string? onConflict = "skip", string subjectType = "Role")
        => new()
        {
            PolicyId = 9,
            SubjectType = subjectType,
            SubjectIds = [1, 2, 3],
            ModelKey = ChatModel,
            OnConflict = onConflict
        };

    /// <summary>策略端口：固定返回一个存在的策略（ID 9）。</summary>
    private static ISysAiQuotaPolicyRepository PolicyRepository()
    {
        var repository = Substitute.For<ISysAiQuotaPolicyRepository>();
        repository.GetAsync(9, Arg.Any<CancellationToken>())
            .Returns(new SysAiQuotaPolicy { Id = 9, Name = "标准", DailyCallLimit = 20, DailyTokenLimit = 200 });
        return repository;
    }

    /// <summary>模型端口：仅具体模型键会被查询，返回一个启用的对话模型。</summary>
    private static ISysAiModelRepository ModelRepository()
    {
        var repository = Substitute.For<ISysAiModelRepository>();
        repository.GetByKeyAsync(ChatModel, Arg.Any<CancellationToken>())
            .Returns(new SysAiModel { ModelKey = ChatModel, ModelType = AiModelTypes.Chat });
        return repository;
    }

    /// <summary>批量绑定仓储：主体 2/3 已存在（分别引用策略 9 与 5）。</summary>
    private static ISysAiQuotaAssignmentRepository BatchRepository()
    {
        var repository = Substitute.For<ISysAiQuotaAssignmentRepository>();
        var samePolicy = SysAiQuotaAssignment.Create(9, "Role", 2, ChatModel);
        samePolicy.Id = 21;
        var otherPolicy = SysAiQuotaAssignment.Create(5, "Role", 3, ChatModel);
        otherPolicy.Id = 31;
        repository.FindExistingAsync("Role", Arg.Any<IReadOnlyCollection<long>>(), ChatModel,
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<long, SysAiQuotaAssignment>>(
                new Dictionary<long, SysAiQuotaAssignment> { [2] = samePolicy, [3] = otherPolicy }));
        return repository;
    }

    private static BatchAiQuotaAssignmentCommandHandler BatchHandler(
        ISysAiQuotaAssignmentRepository repository, IAiQuotaResolver resolver)
        => new(repository, PolicyRepository(), ModelRepository(), resolver, Directory(roleEnabled: true));

    private static ISystemDirectory Directory(bool userEnabled = true, bool deptEnabled = true,
        bool roleEnabled = true)
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(
                userEnabled ? [.. call.Arg<IReadOnlyCollection<long>>()] : []));
        directory.GetEnabledDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(
                deptEnabled ? [.. call.Arg<IReadOnlyCollection<long>>()] : []));
        directory.GetEnabledRoleIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(
                roleEnabled ? [.. call.Arg<IReadOnlyCollection<long>>()] : []));
        return directory;
    }
}
