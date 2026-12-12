using MudAdmin.Api.Contracts.Commands;
using Mediator;
using NSubstitute;
using MudAdmin.Application.Behaviors;
using MudAdmin.Api.Contracts.Persistence;

namespace MudAdmin.UnitTests.Persistence.UnitOfWork;

/// <summary>
/// 事务管道：只有实现 ITransactionalCommand 的 Command 才开启事务；异常回滚，Query/非事务命令直通。
/// </summary>
public class TransactionPipelineBehaviorTests
{
    private sealed record SampleCommand(int Value) : ICommand<int>, ITransactionalCommand;

    private sealed record NonTransactionalCommand(int Value) : ICommand<int>;

    private sealed record SampleQuery(int Value) : IQuery<int>;

    [Fact]
    public async Task 事务性命令应开启并提交()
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
    public async Task 事务性命令异常应回滚并原样抛出()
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
    public async Task 查询与非事务命令不应开启事务()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var queryBehavior = new TransactionPipelineBehavior<SampleQuery, int>(unitOfWork);
        var commandBehavior = new TransactionPipelineBehavior<NonTransactionalCommand, int>(unitOfWork);

        await queryBehavior.Handle(new SampleQuery(5), (_, _) => ValueTask.FromResult(5), CancellationToken.None);
        await commandBehavior.Handle(new NonTransactionalCommand(5), (_, _) => ValueTask.FromResult(5),
            CancellationToken.None);

        await unitOfWork.DidNotReceive().BeginAsync(Arg.Any<CancellationToken>());
    }
}
