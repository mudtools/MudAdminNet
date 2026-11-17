using Mediator;
using NSubstitute;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Application.Behaviors;
using RuoYi.Application.Demo;
using RuoYi.Application.Common.Ports;
using RuoYi.Domain.Common;
using RuoYi.Application.Demo.Ports;
using RuoYi.Domain.Demo;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.UnitTests;

/// <summary>
/// 应用层写侧用例测试：Handler 只依赖仓储端口，可用 NSubstitute 完全替身，不需要数据库/ORM。
/// 领域规则（不变量/幂等）由聚合自身保证，见 <see cref="DomainModelTests"/>。
/// </summary>
public class TestDemoCommandHandlerTests
{
    [Fact]
    public async Task 新增应通过聚合工厂构造并返回仓储回填的主键()
    {
        var repository = Substitute.For<ITestDemoRepository>();
        repository.AddAsync(Arg.Any<TestDemo>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<TestDemo>().Id = 1024L; // 模拟持久化 AOP 的雪花主键回填
                return Task.CompletedTask;
            });

        var handler = new AddTestDemoCommandHandler(repository);
        var id = await handler.Handle(new AddTestDemoCommand(new TestDemoBo
        {
            TestKey = "k",
            Value = "v",
            OrderNum = 3
        }), CancellationToken.None);

        Assert.Equal(1024L, id);
        await repository.Received(1).AddAsync(Arg.Is<TestDemo>(e =>
            e.TestKey == "k" && e.Value == "v" && e.OrderNum == 3 && e.Version == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改不存在时应返回null且不写库()
    {
        var repository = Substitute.For<ITestDemoRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((TestDemo?)null);

        var handler = new UpdateTestDemoCommandHandler(repository);
        var result = await handler.Handle(new UpdateTestDemoCommand(new TestDemoBo { Id = 9 }), CancellationToken.None);

        Assert.Null(result);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<TestDemo>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改存在时应调用聚合行为并返回主键()
    {
        var entity = new TestDemo { Id = 9, Value = "v1", Version = 3 };
        var repository = Substitute.For<ITestDemoRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new UpdateTestDemoCommandHandler(repository);
        var result = await handler.Handle(new UpdateTestDemoCommand(new TestDemoBo { Id = 9, Value = "v2" }),
            CancellationToken.None);

        Assert.Equal(9L, result);
        Assert.Equal("v2", entity.Value);
        Assert.Single(entity.DomainEvents);
        await repository.Received(1).UpdateAsync(entity, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 乐观锁冲突时抛出并发异常()
    {
        var entity = new TestDemo { Id = 9, Value = "v1", Version = 3 };
        var repository = Substitute.For<ITestDemoRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new UpdateTestDemoCommandHandler(repository);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await handler.Handle(new UpdateTestDemoCommand(new TestDemoBo { Id = 9, Value = "v2" }),
                CancellationToken.None));
    }

    [Fact]
    public async Task 删除空集合应直接返回0且不触库()
    {
        var repository = Substitute.For<ITestDemoRepository>();
        var handler = new DeleteTestDemoCommandHandler(repository);

        var affected = await handler.Handle(new DeleteTestDemoCommand([]), CancellationToken.None);

        Assert.Equal(0, affected);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除应透传主键集合并返回受影响行数()
    {
        var repository = Substitute.For<ITestDemoRepository>();
        repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(2);

        var handler = new DeleteTestDemoCommandHandler(repository);
        var affected = await handler.Handle(new DeleteTestDemoCommand([1, 2]), CancellationToken.None);

        Assert.Equal(2, affected);
        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 2),
            Arg.Any<CancellationToken>());
    }
}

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
