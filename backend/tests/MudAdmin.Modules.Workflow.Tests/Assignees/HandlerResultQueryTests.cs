using FreeSql;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.ReadModels;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 设计器办理人列表（handler-result）的查询参数透传。
/// 重点回归：左侧部门树的选中项必须真正作为部门条件下发，否则点树会被静默忽略。
/// </summary>
public class HandlerResultQueryTests
{
    private static readonly DirectoryPage EmptyPage = new(0, []);

    private static ISystemDirectory Directory() => Substitute.For<ISystemDirectory>();

    private static void ArrangeTree(ISystemDirectory directory)
        => directory.GetDeptsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DirectoryDept>>([]));

    [Fact]
    public async Task 岗位页签把部门树选中项作为部门条件下发()
    {
        var directory = Directory();
        directory.ListPostsAsync("post", "工程师", 12L, 1, 10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(EmptyPage));
        ArrangeTree(directory);

        var handler = new GetHandlerResultQueryHandler(Substitute.For<IFreeSql>(), directory);
        var result = await handler.Handle(new GetHandlerResultQuery(new HandlerQueryBo
        {
            HandlerType = "岗位",
            HandlerCode = "post",
            HandlerName = "工程师",
            GroupId = "12"
        }), CancellationToken.None);

        await directory.Received(1)
            .ListPostsAsync("post", "工程师", 12L, 1, 10, Arg.Any<CancellationToken>());
        Assert.Empty(result.HandlerAuths.Rows);
    }

    [Fact]
    public async Task 用户页签把部门树选中项作为部门条件下发()
    {
        var directory = Directory();
        directory.ListUsersAsync("zhang", "张三", 12L, 1, 10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(EmptyPage));
        ArrangeTree(directory);

        var handler = new GetHandlerResultQueryHandler(Substitute.For<IFreeSql>(), directory);
        await handler.Handle(new GetHandlerResultQuery(new HandlerQueryBo
        {
            HandlerType = "用户",
            HandlerCode = "zhang",
            HandlerName = "张三",
            GroupId = "12"
        }), CancellationToken.None);

        await directory.Received(1)
            .ListUsersAsync("zhang", "张三", 12L, 1, 10, Arg.Any<CancellationToken>());
    }
}