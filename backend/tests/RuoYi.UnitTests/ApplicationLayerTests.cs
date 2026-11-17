using Mediator;
using NSubstitute;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Application.Behaviors;
using RuoYi.Application.Demo;
using RuoYi.Domain.Common;
using RuoYi.Domain.Demo;

namespace RuoYi.UnitTests;

/// <summary>
/// 应用层写侧用例测试（方案 B 的收益验证）：
/// Handler 只依赖仓储端口，可用 NSubstitute 完全替身，不需要数据库/ORM。
/// </summary>
public class TestDemoCommandHandlerTests
{
    [Fact]
    public async Task 新增应写入实体并返回仓储回填的主键()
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
        repository.ExistsAsync(9L, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new UpdateTestDemoCommandHandler(repository);
        var result = await handler.Handle(new UpdateTestDemoCommand(new TestDemoBo { Id = 9 }), CancellationToken.None);

        Assert.Null(result);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<TestDemo>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改存在时应整行更新并返回主键()
    {
        var repository = Substitute.For<ITestDemoRepository>();
        repository.ExistsAsync(9L, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new UpdateTestDemoCommandHandler(repository);
        var result = await handler.Handle(new UpdateTestDemoCommand(new TestDemoBo { Id = 9, Value = "v2" }),
            CancellationToken.None);

        Assert.Equal(9L, result);
        await repository.Received(1).UpdateAsync(Arg.Is<TestDemo>(e => e.Id == 9 && e.Value == "v2"),
            Arg.Any<CancellationToken>());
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
/// 事务管道：只有 Command 开事务，异常回滚，Query 直通（docs §3.2 管道顺序）。
/// </summary>
public class TransactionPipelineBehaviorTests
{
    private sealed record SampleCommand(int Value) : ICommand<int>;

    private sealed record SampleQuery(int Value) : IQuery<int>;

    [Fact]
    public async Task 命令应开启并提交事务()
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
    public async Task 命令异常应回滚并原样抛出()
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
    public async Task 查询不应开启事务()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var behavior = new TransactionPipelineBehavior<SampleQuery, int>(unitOfWork);

        var result = await behavior.Handle(new SampleQuery(5), (_, _) => ValueTask.FromResult(5),
            CancellationToken.None);

        Assert.Equal(5, result);
        await unitOfWork.DidNotReceive().BeginAsync(Arg.Any<CancellationToken>());
    }
}
