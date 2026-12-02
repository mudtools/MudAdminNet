using MudAdmin.Ai;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;

using NSubstitute;

namespace MudAdmin.UnitTests;

/// <summary>
/// D3：AI 业务只读工具必须走"按调用者数据范围裁剪"的目录端口
/// （docs/ai-dialog-multiclient-enhancement-plan.md §6 D3）。
/// 断言的是"调用了哪个端口"，而不是 SQL 细节——SQL 侧由目录查询与数据权限拦截共同保证。
/// </summary>
public sealed class AiBusinessToolScopeTests
{
    private const string ChatPermission = "ai:chat:use";

    [Fact]
    public async Task 部门树只取裁剪端口并以可见子树为根()
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetScopedDeptsAsync(ChatPermission, Arg.Any<CancellationToken>())
            .Returns([
                new DirectoryDept(1, 0, "总公司", 1),
                new DirectoryDept(3, 1, "研发部", 1)
            ]);
        var service = new AiBusinessToolService(directory, Substitute.For<IDictService>());

        var json = await service.GetDepartmentTreeJsonAsync();

        await directory.Received(1).GetScopedDeptsAsync(ChatPermission, Arg.Any<CancellationToken>());
        // 治理用途的全量接口绝不能被使用者侧工具调用
        await directory.DidNotReceive().GetDeptsAsync(Arg.Any<CancellationToken>());
        Assert.Contains("\"total\":2", json);
        Assert.Contains("研发部", json);
    }

    [Fact]
    public async Task 部门范围为空时返回空树而不是全量()
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetScopedDeptsAsync(ChatPermission, Arg.Any<CancellationToken>())
            .Returns([]);
        var service = new AiBusinessToolService(directory, Substitute.For<IDictService>());

        var json = await service.GetDepartmentTreeJsonAsync();

        Assert.Contains("\"total\":0", json);
        Assert.DoesNotContain("总公司", json);
    }

    [Fact]
    public async Task 用户搜索带上权限码并限制条数上限()
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.ListUsersInScopeAsync(null, "张", null, 1, 20, ChatPermission, Arg.Any<CancellationToken>())
            .Returns(new DirectoryPage(1, [new DirectoryItem(7, "zhang", "张三", 2, null)]));
        var service = new AiBusinessToolService(directory, Substitute.For<IDictService>());

        // 传入 999 应被收敛到 20（避免一次拉全表给模型）
        var json = await service.SearchUsersJsonAsync("张", 999);

        await directory.Received(1).ListUsersInScopeAsync(null, "张", null, 1, 20, ChatPermission,
            Arg.Any<CancellationToken>());
        await directory.DidNotReceive().ListUsersAsync(Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<long?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Assert.Contains("张三", json);
        Assert.Contains("\"total\":1", json);
    }
}
