using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed class FlowTaskWriteCoordinatorTests
{
    private const long UserId = 7;
    private const long TaskId = 99;
    private static readonly int[] OrderedItems = [1, 2];
    private static readonly int[] ReversedItems = [2, 1];

    [Fact]
    public async Task 已完成回执重放优先于任务版本校验()
    {
        var receipts = new FakeReceiptStore();
        var runtime = Substitute.For<IFlowEngineRepository>();
        var task = new FlowTask { Id = TaskId, Version = 1 };
        runtime.GetTaskAsync(TaskId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FlowTask?>(task));
        var coordinator = Coordinator(receipts, runtime);
        var writes = 0;

        Assert.True(await coordinator.ExecuteAsync(TaskId, 1, "stable-key", "complete",
            new { Message = "同意" }, _ => { writes++; return Task.FromResult(true); }, default));

        task.Version = 2;
        Assert.True(await coordinator.ExecuteAsync(TaskId, 1, " stable-key ", "complete",
            new { Message = "同意" }, _ => { writes++; return Task.FromResult(false); }, default));
        Assert.Equal(1, writes);
    }

    [Fact]
    public async Task 同键不同请求返回稳定冲突且不执行业务写入()
    {
        var receipts = new FakeReceiptStore();
        var runtime = RuntimeWithVersion(1);
        var coordinator = Coordinator(receipts, runtime);
        await coordinator.ExecuteAsync(TaskId, 1, "stable-key", "complete",
            new { Message = "同意" }, _ => Task.FromResult(true), default);

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            TaskId, 1, "stable-key", "complete", new { Message = "驳回" },
            _ => Task.FromResult(true), default));

        Assert.Equal(ErrorCodes.IdempotencyKeyReused, error.ErrorCode);
        Assert.Equal(global::MudAdmin.SharedKernel.Domain.HttpStatus.Conflict, error.Code);
    }

    [Fact]
    public async Task 待处理回执返回正在办理且不重复写入()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts, RuntimeWithVersion(1));
        var writes = 0;
        await coordinator.ExecuteAsync(TaskId, 1, "stable-key", "complete",
            new { Message = "同意" }, _ => { writes++; return Task.FromResult(true); }, default);
        receipts.Items[(UserId, "stable-key")].Status = FlowTaskWriteReceiptStatus.Pending;

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            TaskId, 1, "stable-key", "complete", new { Message = "同意" },
            _ => { writes++; return Task.FromResult(true); }, default));

        Assert.Equal(ErrorCodes.TaskAlreadyProcessed, error.ErrorCode);
        Assert.Equal(1, writes);
    }

    [Fact]
    public async Task 新键与旧版本在写入前拒绝且不落回执()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts, RuntimeWithVersion(2));
        var writes = 0;

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            TaskId, 1, "new-key", "complete", new { Message = "同意" },
            _ => { writes++; return Task.FromResult(true); }, default));

        Assert.Equal(ErrorCodes.TaskStale, error.ErrorCode);
        Assert.Equal(0, writes);
        Assert.Empty(receipts.Items);
    }

    [Fact]
    public async Task 回执唯一键竞争映射为稳定办理冲突()
    {
        var receipts = new FakeReceiptStore
        {
            AddException = new InvalidOperationException("UNIQUE constraint failed: flow_task_write_receipt.user_id")
        };
        var coordinator = Coordinator(receipts, RuntimeWithVersion(1));
        var writes = 0;

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            TaskId, 1, "stable-key", "complete", new { Message = "同意" },
            _ => { writes++; return Task.FromResult(true); }, default));

        Assert.Equal(ErrorCodes.TaskAlreadyProcessed, error.ErrorCode);
        Assert.Equal(0, writes);
    }

    [Fact]
    public async Task 回执写入的非唯一数据库异常原样抛出()
    {
        var failure = new InvalidOperationException("database is locked");
        var receipts = new FakeReceiptStore { AddException = failure };
        var coordinator = Coordinator(receipts, RuntimeWithVersion(1));

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.ExecuteAsync(
            TaskId, 1, "stable-key", "complete", new { },
            _ => Task.FromResult(true), default));

        Assert.Same(failure, actual);
    }

    [Fact]
    public async Task 请求指纹排序对象键且保留数组顺序()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts, RuntimeWithVersion(1));
        await coordinator.ExecuteAsync(TaskId, 1, "stable-key", "complete",
            new { Z = 1, A = new { Y = 2, X = 3 }, Items = OrderedItems },
            _ => Task.FromResult(true), default);

        Assert.True(await coordinator.ExecuteAsync(TaskId, 1, "stable-key", "complete",
            new { Items = OrderedItems, A = new { X = 3, Y = 2 }, Z = 1 },
            _ => Task.FromResult(false), default));

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            TaskId, 1, "stable-key", "complete",
            new { Z = 1, A = new { Y = 2, X = 3 }, Items = ReversedItems },
            _ => Task.FromResult(true), default));
        Assert.Equal(ErrorCodes.IdempotencyKeyReused, error.ErrorCode);
    }

    [Fact]
    public async Task 业务写入抛出版本冲突时映射为任务过期()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts, RuntimeWithVersion(1));

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync<bool>(
            TaskId, 1, "stable-key", "complete", new { },
            _ => throw new ConcurrencyConflictException("冲突"), default));

        Assert.Equal(ErrorCodes.TaskStale, error.ErrorCode);
    }

    private static IFlowEngineRepository RuntimeWithVersion(int version)
    {
        var runtime = Substitute.For<IFlowEngineRepository>();
        runtime.GetTaskAsync(TaskId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<FlowTask?>(new FlowTask { Id = TaskId, Version = version }));
        return runtime;
    }

    private static FlowTaskWriteCoordinator Coordinator(IFlowTaskWriteReceiptStore receipts,
        IFlowEngineRepository runtime)
        => new(receipts, runtime, new FakeCurrentUser());

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser LoginUser { get; } = new() { UserId = UserId };
    }

    private sealed class FakeReceiptStore : IFlowTaskWriteReceiptStore
    {
        public Dictionary<(long UserId, string Key), FlowTaskWriteReceipt> Items { get; } = [];
        public Exception? AddException { get; init; }

        public Task<FlowTaskWriteReceipt?> GetAsync(long userId, string idempotencyKey,
            CancellationToken ct = default)
            => Task.FromResult(Items.GetValueOrDefault((userId, idempotencyKey)));

        public Task AddAsync(FlowTaskWriteReceipt receipt, CancellationToken ct = default)
        {
            if (AddException is not null)
            {
                throw AddException;
            }
            receipt.Id = Items.Count + 1;
            Items[(receipt.UserId, receipt.IdempotencyKey)] = receipt;
            return Task.CompletedTask;
        }

        public Task CompleteAsync(long receiptId, string resultType, string resultJson,
            CancellationToken ct = default)
        {
            var receipt = Items.Values.Single(item => item.Id == receiptId);
            receipt.Status = FlowTaskWriteReceiptStatus.Completed;
            receipt.ResultType = resultType;
            receipt.ResultJson = resultJson;
            return Task.CompletedTask;
        }
    }
}