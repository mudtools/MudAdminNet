using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed class FlowStartWriteCoordinatorTests
{
    private const long UserId = 7;
    private static readonly int[] OrderedItems = [1, 2];
    private static readonly int[] ReversedItems = [2, 1];

    [Fact]
    public async Task 同键重放返回强类型原结果且不重复写入()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts);
        var writes = 0;

        var first = await coordinator.ExecuteAsync("stable-key", "formStart", "7",
            new { DefinitionId = 7, FormData = new { reason = "事假", days = 2 } },
            _ => { writes++; return Task.FromResult(new FlowStartVo { ProcessInstanceId = 1001, TaskId = 2002 }); },
            default);
        var second = await coordinator.ExecuteAsync(" stable-key ", "formStart", "7",
            new { DefinitionId = 7, FormData = new { reason = "事假", days = 2 } },
            _ => { writes++; return Task.FromResult(new FlowStartVo { ProcessInstanceId = 9999, TaskId = 8888 }); },
            default);

        Assert.Equal(1, writes);
        Assert.Equal(1001, second.ProcessInstanceId);
        Assert.Equal(2002, second.TaskId);
        Assert.Equal(first.ProcessInstanceId, second.ProcessInstanceId);
        Assert.Equal(FlowStartWriteReceiptStatus.Completed, receipts.Items[(UserId, "stable-key")].Status);
    }

    [Fact]
    public async Task 同键不同请求返回稳定冲突且不执行业务写入()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts);
        await coordinator.ExecuteAsync("stable-key", "formStart", "7",
            new { DefinitionId = 7, FormData = new { reason = "事假", days = 2 } },
            _ => Task.FromResult(new FlowStartVo { ProcessInstanceId = 1 }), default);
        var writes = 0;

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            "stable-key", "formStart", "7",
            new { DefinitionId = 7, FormData = new { reason = "病假", days = 2 } },
            _ => { writes++; return Task.FromResult(new FlowStartVo { ProcessInstanceId = 2 }); }, default));

        Assert.Equal(ErrorCodes.IdempotencyKeyReused, error.ErrorCode);
        Assert.Equal(HttpStatus.Conflict, error.Code);
        Assert.Equal(0, writes);
    }

    [Fact]
    public async Task 同键切换操作类型视为不同请求()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts);
        await coordinator.ExecuteAsync("stable-key", "formStart", "7", new { DefinitionId = 7 },
            _ => Task.FromResult(new FlowStartVo { ProcessInstanceId = 1 }), default);

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            "stable-key", "taskStart", "7", new { DefinitionId = 7 },
            _ => Task.FromResult(new FlowStartVo { ProcessInstanceId = 2 }), default));

        Assert.Equal(ErrorCodes.IdempotencyKeyReused, error.ErrorCode);
    }

    [Fact]
    public async Task 待处理回执返回正在发起且不重复写入()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts);
        var writes = 0;
        await coordinator.ExecuteAsync("stable-key", "formStart", "7", new { DefinitionId = 7 },
            _ => { writes++; return Task.FromResult(new FlowStartVo { ProcessInstanceId = 1 }); }, default);
        receipts.Items[(UserId, "stable-key")].Status = FlowStartWriteReceiptStatus.Pending;

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            "stable-key", "formStart", "7", new { DefinitionId = 7 },
            _ => { writes++; return Task.FromResult(new FlowStartVo { ProcessInstanceId = 2 }); }, default));

        Assert.Equal(ErrorCodes.TaskAlreadyProcessed, error.ErrorCode);
        Assert.Equal(1, writes);
    }

    [Fact]
    public async Task 无幂等键时不落回执且每次执行业务写入()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts);
        var writes = 0;

        await coordinator.ExecuteAsync(null, "formStart", "7", new { DefinitionId = 7 },
            _ => { writes++; return Task.FromResult(new FlowStartVo { ProcessInstanceId = writes }); }, default);
        await coordinator.ExecuteAsync("  ", "formStart", "7", new { DefinitionId = 7 },
            _ => { writes++; return Task.FromResult(new FlowStartVo { ProcessInstanceId = writes }); }, default);

        Assert.Equal(2, writes);
        Assert.Empty(receipts.Items);
    }

    [Fact]
    public async Task 回执唯一键竞争映射为正在发起()
    {
        var receipts = new FakeReceiptStore
        {
            AddException = new InvalidOperationException("UNIQUE constraint failed: flow_start_write_receipt.user_id")
        };
        var coordinator = Coordinator(receipts);
        var writes = 0;

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            "stable-key", "formStart", "7", new { DefinitionId = 7 },
            _ => { writes++; return Task.FromResult(new FlowStartVo()); }, default));

        Assert.Equal(ErrorCodes.TaskAlreadyProcessed, error.ErrorCode);
        Assert.Equal(0, writes);
    }

    [Fact]
    public async Task 回执写入的非唯一数据库异常原样抛出()
    {
        var failure = new InvalidOperationException("database is locked");
        var receipts = new FakeReceiptStore { AddException = failure };
        var coordinator = Coordinator(receipts);

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.ExecuteAsync(
            "stable-key", "formStart", "7", new { },
            _ => Task.FromResult(new FlowStartVo()), default));

        Assert.Same(failure, actual);
    }

    [Fact]
    public async Task 业务写入失败透传且不完成回执()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts);
        var completed = 0;
        receipts.OnComplete = () => completed++;

        var error = await Assert.ThrowsAsync<DomainException>(() => coordinator.ExecuteAsync(
            "stable-key", "formStart", "7", new { DefinitionId = 7 },
            _ => throw new DomainException("定义已变更"), default));

        Assert.Equal("定义已变更", error.Message);
        Assert.Equal(0, completed);
        Assert.Equal(FlowStartWriteReceiptStatus.Pending, receipts.Items[(UserId, "stable-key")].Status);
    }

    [Fact]
    public async Task 请求指纹排序对象键且保留数组顺序()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts);
        await coordinator.ExecuteAsync("stable-key", "formStart", "7",
            new { Z = 1, A = new { Y = 2, X = 3 }, Items = OrderedItems },
            _ => Task.FromResult(new FlowStartVo { ProcessInstanceId = 1 }), default);

        var replay = await coordinator.ExecuteAsync("stable-key", "formStart", "7",
            new { Items = OrderedItems, A = new { X = 3, Y = 2 }, Z = 1 },
            _ => Task.FromResult(new FlowStartVo { ProcessInstanceId = 2 }), default);
        Assert.Equal(1, replay.ProcessInstanceId);

        var error = await Assert.ThrowsAsync<ServiceException>(() => coordinator.ExecuteAsync(
            "stable-key", "formStart", "7",
            new { Z = 1, A = new { Y = 2, X = 3 }, Items = ReversedItems },
            _ => Task.FromResult(new FlowStartVo { ProcessInstanceId = 3 }), default));
        Assert.Equal(ErrorCodes.IdempotencyKeyReused, error.ErrorCode);
    }

    [Fact]
    public async Task 超过长度上限的幂等键在写入前拒绝()
    {
        var receipts = new FakeReceiptStore();
        var coordinator = Coordinator(receipts);
        var writes = 0;

        var error = await Assert.ThrowsAsync<DomainException>(() => coordinator.ExecuteAsync(
            new string('k', 129), "formStart", "7", new { },
            _ => { writes++; return Task.FromResult(new FlowStartVo()); }, default));

        Assert.Contains("幂等键", error.Message);
        Assert.Equal(0, writes);
        Assert.Empty(receipts.Items);
    }

    private static FlowStartWriteCoordinator Coordinator(IFlowStartWriteReceiptStore receipts)
        => new(receipts, new FakeCurrentUser());

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser LoginUser { get; } = new() { UserId = UserId };
    }

    private sealed class FakeReceiptStore : IFlowStartWriteReceiptStore
    {
        public Dictionary<(long UserId, string Key), FlowStartWriteReceipt> Items { get; } = [];
        public Exception? AddException { get; init; }
        public Action? OnComplete { get; set; }

        public Task<FlowStartWriteReceipt?> GetAsync(long userId, string idempotencyKey,
            CancellationToken ct = default)
            => Task.FromResult(Items.GetValueOrDefault((userId, idempotencyKey)));

        public Task AddAsync(FlowStartWriteReceipt receipt, CancellationToken ct = default)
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
            OnComplete?.Invoke();
            var receipt = Items.Values.Single(item => item.Id == receiptId);
            receipt.Status = FlowStartWriteReceiptStatus.Completed;
            receipt.ResultType = resultType;
            receipt.ResultJson = resultJson;
            return Task.CompletedTask;
        }
    }
}
