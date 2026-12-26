using MudAdmin.Api.Contracts.Commands;
using Mediator;
using NSubstitute;
using MudAdmin.Application.Behaviors;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.SharedKernel.Transactions;

namespace MudAdmin.UnitTests.Persistence.UnitOfWork;

/// <summary>
/// 事务管道：所有 ICommand 默认开启事务，仅 INonTransactionalCommand 退出；
/// 补偿为独立外层行为，回滚完成后执行、失败不掩盖原始异常。
/// </summary>
public class TransactionPipelineBehaviorTests
{
    private sealed record SampleCommand(int Value) : ICommand<int>;

    private sealed record NonTransactionalCommand(int Value) : ICommand<int>, INonTransactionalCommand;

    private sealed record SampleQuery(int Value) : IQuery<int>;

    private sealed record CompensatingCommand(int Value) : ICommand<int>, ICompensatingCommand
    {
        private Func<CancellationToken, Task>? _compensation;

        public void SetCompensation(Func<CancellationToken, Task> compensation) => _compensation = compensation;

        public Task CompensateAsync(CancellationToken ct = default)
        {
            var compensation = _compensation;
            _compensation = null;
            return compensation is null ? Task.CompletedTask : compensation(ct);
        }
    }

    [Fact]
    public async Task 默认命令应开启并提交()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var behavior = new TransactionPipelineBehavior<SampleCommand, int>(unitOfWork);

        var result = await behavior.Handle(new SampleCommand(7), (_, _) => ValueTask.FromResult(7),
            CancellationToken.None);

        Assert.Equal(7, result);
        await unitOfWork.Received(1).BeginAsync(Arg.Any<CancellationToken>());
        await unitOfWork.Received(1).CommitAsync(Arg.Any<CancellationToken>());
        await unitOfWork.DidNotReceive().RollbackAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 默认命令异常应回滚并原样抛出()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var behavior = new TransactionPipelineBehavior<SampleCommand, int>(unitOfWork);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await behavior.Handle(new SampleCommand(1),
                (_, _) => throw new InvalidOperationException("boom"), CancellationToken.None));

        Assert.Equal("boom", ex.Message);
        await unitOfWork.Received(1).RollbackAsync(Arg.Any<CancellationToken>());
        await unitOfWork.DidNotReceive().CommitAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// 回滚前登记当前逻辑流的失败根因：内层回滚据此标记 rollback-only，
    /// 最终由 TransactionAbortedException 携带；Take 后即清空（后到异常可再登记）。
    /// </summary>
    [Fact]
    public async Task 异常路径应登记首次业务根因供内层回滚取用()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        Exception? reported = null;
        unitOfWork.When(u => u.RollbackAsync(Arg.Any<CancellationToken>()))
            .Do(_ => reported = TransactionFailureContext.Take());
        var behavior = new TransactionPipelineBehavior<SampleCommand, int>(unitOfWork);

        var failure = new InvalidOperationException("boom");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await behavior.Handle(new SampleCommand(1),
                (_, _) => throw failure, CancellationToken.None));

        Assert.Same(failure, ex);
        Assert.Same(failure, reported);
        // 已取走：同一逻辑流不残留，避免污染下一次失败
        Assert.Null(TransactionFailureContext.Take());
    }

    [Fact]
    public async Task 回滚失败不应覆盖原始业务异常()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        unitOfWork.RollbackAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException(
                "Connection must be Open; current state is Broken")));
        var behavior = new TransactionPipelineBehavior<SampleCommand, int>(unitOfWork);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await behavior.Handle(new SampleCommand(1),
                (_, _) => throw new InvalidOperationException("boom"), CancellationToken.None));

        Assert.Equal("boom", ex.Message);
        await unitOfWork.Received(1).RollbackAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 显式退出事务的命令与查询不应开启事务()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var queryBehavior = new TransactionPipelineBehavior<SampleQuery, int>(unitOfWork);
        var commandBehavior = new TransactionPipelineBehavior<NonTransactionalCommand, int>(unitOfWork);

        await queryBehavior.Handle(new SampleQuery(5), (_, _) => ValueTask.FromResult(5), CancellationToken.None);
        await commandBehavior.Handle(new NonTransactionalCommand(5), (_, _) => ValueTask.FromResult(5),
            CancellationToken.None);

        await unitOfWork.DidNotReceive().BeginAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 补偿行为应在回滚之后执行且使用None令牌()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var calls = new List<string>();
        unitOfWork.RollbackAsync(Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls.Add("rollback");
                return Task.CompletedTask;
            });

        var transaction = new TransactionPipelineBehavior<CompensatingCommand, int>(unitOfWork);
        var compensation = new CompensationBehavior<CompensatingCommand, int>();
        var command = new CompensatingCommand(1);
        var compensationTokens = new List<CancellationToken>();
        command.SetCompensation(ct =>
        {
            calls.Add("compensate");
            compensationTokens.Add(ct);
            return Task.CompletedTask;
        });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            compensation.Handle(command, (request, ct) => transaction.Handle(request,
                (_, _) => throw new InvalidOperationException("boom"), ct), CancellationToken.None).AsTask());

        Assert.Equal("boom", exception.Message);
        Assert.Equal(["rollback", "compensate"], calls);
        var token = Assert.Single(compensationTokens);
        Assert.Equal(CancellationToken.None, token);
    }

    [Fact]
    public async Task 补偿失败不应掩盖原始业务异常()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var transaction = new TransactionPipelineBehavior<CompensatingCommand, int>(unitOfWork);
        var compensation = new CompensationBehavior<CompensatingCommand, int>();
        var command = new CompensatingCommand(1);
        command.SetCompensation(_ => throw new InvalidOperationException("compensation boom"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            compensation.Handle(command, (request, ct) => transaction.Handle(request,
                (_, _) => throw new InvalidOperationException("boom"), ct), CancellationToken.None).AsTask());

        Assert.Equal("boom", exception.Message);
    }

    [Fact]
    public async Task 成功路径不应触发补偿()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var transaction = new TransactionPipelineBehavior<CompensatingCommand, int>(unitOfWork);
        var compensation = new CompensationBehavior<CompensatingCommand, int>();
        var command = new CompensatingCommand(1);
        var compensated = false;
        command.SetCompensation(_ =>
        {
            compensated = true;
            return Task.CompletedTask;
        });

        await compensation.Handle(command, (request, ct) => transaction.Handle(request,
            (_, _) => ValueTask.FromResult(1), ct), CancellationToken.None);

        Assert.False(compensated);
        await unitOfWork.Received(1).CommitAsync(Arg.Any<CancellationToken>());
    }
}
