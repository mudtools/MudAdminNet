using NSubstitute;

using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Application.Ports;

namespace MudAdmin.Modules.OrgSync.Tests;

/// <summary>账号策略用例：认领优先级、冲突跳过、合成账号与停用标记。</summary>
public sealed class OrgSyncAccountPolicyTests
{
    private const string Source = "feishu:tenant-a";

    private static readonly IReadOnlyDictionary<string, long> Empty = new Dictionary<string, long>();

    private static OrgUserNode User(
        string externalId = "eu1",
        string userName = "zhangsan",
        string nickName = "张三",
        string? employeeNo = "E001",
        string[]? depts = null,
        bool removed = false)
        => new(externalId, null, userName, nickName, employeeNo, $"{userName}@example.com", "13800000000",
            null, null, depts ?? ["dept-a"], null, Enabled: true, RemovedInSource: removed);

    private static OrgAccountContext Context(
        IReadOnlyList<OrgUserNode>? users = null,
        IReadOnlyDictionary<string, long>? byExternal = null,
        IReadOnlyDictionary<string, long>? byUnion = null,
        IReadOnlyDictionary<string, long>? byEmployeeNo = null,
        IReadOnlyDictionary<string, long>? byNick = null,
        IReadOnlyDictionary<string, long>? byName = null,
        IReadOnlyDictionary<string, long>? userIdsByName = null,
        IReadOnlyDictionary<string, long>? userIdsByNickName = null,
        IReadOnlyDictionary<string, long>? managerIds = null)
        => new(Source, "feishu", users ?? [User()],
            byExternal ?? Empty,
            byUnion ?? Empty,
            byEmployeeNo ?? Empty,
            byNick ?? Empty,
            byName ?? Empty,
            userIdsByName ?? Empty,
            userIdsByNickName ?? Empty,
            new Dictionary<string, long> { ["总公司/研发部"] = 10 },
            new Dictionary<string, string> { ["dept-a"] = "总公司/研发部" },
            managerIds ?? Empty);

    private static OrgSyncAccountPolicy CreatePolicy(
        IEnumerable<string>? existingUserNames = null,
        IEnumerable<string>? existingNickNames = null,
        IEnumerable<string>? existingEmployeeNos = null)
    {
        var queries = Substitute.For<IOrgAccountQueries>();
        queries.ListExistingUserNamesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(existingUserNames?.ToArray() ?? []);
        queries.ListExistingNickNamesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(existingNickNames?.ToArray() ?? []);
        queries.ListExistingEmployeeNosAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(existingEmployeeNos?.ToArray() ?? []);
        return new OrgSyncAccountPolicy(queries);
    }

    [Fact]
    public async Task union_id命中应归并到既有本地用户()
    {
        var ctx = Context(byUnion: new Dictionary<string, long> { ["union-1"] = 888 });
        var node = User();
        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx with { Users = [node with { UnionId = "union-1" }] }));

        Assert.Equal(888, decision.LocalUserId);
        Assert.True(decision.Exists);
        Assert.Contains(decision.Warnings, w => w.Contains("union_id"));
    }

    [Fact]
    public async Task 工号命中应归并()
    {
        var ctx = Context(byEmployeeNo: new Dictionary<string, long> { ["E001"] = 777 });

        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx));

        Assert.Equal(777, decision.LocalUserId);
    }

    [Fact]
    public async Task 昵称加主部门命中应归并()
    {
        var ctx = Context(byNick: new Dictionary<string, long> { ["user|张三|总公司/研发部"] = 666 });

        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx));

        Assert.Equal(666, decision.LocalUserId);
    }

    [Fact]
    public async Task 账号加主部门命中应归并()
    {
        var ctx = Context(byName: new Dictionary<string, long> { ["user|zhangsan|总公司/研发部"] = 555 });

        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx));

        Assert.Equal(555, decision.LocalUserId);
    }

    [Fact]
    public async Task 无账号名且无工号邮箱应按外部标识合成()
    {
        var ctx = Context();

        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx with
        {
            Users = [User(userName: null!, employeeNo: null!)]
        }));

        Assert.StartsWith("feishu_", decision.Node.UserName);
        Assert.Contains(decision.Warnings, w => w.Contains("合成"));
    }

    [Fact]
    public async Task 无账号名但存在工号应优先用工号合成()
    {
        var ctx = Context();

        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx with { Users = [User(userName: null!)] }));

        Assert.Equal("e001", decision.Node.UserName);
        Assert.Contains(decision.Warnings, w => w.Contains("合成"));
    }

    [Fact]
    public async Task 账号名被他人占用应跳过()
    {
        var policy = CreatePolicy(existingUserNames: ["zhangsan"]);

        var decision = Assert.Single(await policy.DecideAsync(Context()));

        Assert.True(decision.Skip);
        Assert.Contains(decision.Warnings, w => w.Contains("账号名"));
    }

    [Fact]
    public async Task 昵称冲突应跳过()
    {
        var policy = CreatePolicy(existingNickNames: ["张三"]);

        var decision = Assert.Single(await policy.DecideAsync(Context()));

        Assert.True(decision.Skip);
        Assert.Contains(decision.Warnings, w => w.Contains("昵称"));
    }

    [Fact]
    public async Task 昵称缺失应回退为账号名()
    {
        var decision = Assert.Single(await CreatePolicy().DecideAsync(Context(users: [User(nickName: "")])));

        Assert.Equal("zhangsan", decision.Node.NickName);
    }

    [Fact]
    public async Task 主部门未匹配应跳过()
    {
        var ctx = Context() with
        {
            PathByDeptExternalId = new Dictionary<string, string>(),
            DeptIdsByPath = new Dictionary<string, long>()
        };

        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx));

        Assert.True(decision.Skip);
        Assert.Equal(0, decision.PrimaryDeptId);
    }

    [Fact]
    public async Task 三方离职应标记停用()
    {
        var decision = Assert.Single(await CreatePolicy()
            .DecideAsync(Context(users: [User(removed: true)])));

        Assert.True(decision.Disable);
    }

    [Fact]
    public async Task 主管指向自己应清空汇报线()
    {
        var ctx = Context(users: [User() with { ExternalUserId = "eu1", ManagerExternalUserId = "eu1" }],
            managerIds: new Dictionary<string, long> { ["eu1"] = 900 });

        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx));

        Assert.Null(decision.ManagerLocalId);
    }

    [Fact]
    public async Task 主管命中其他本地用户应写入汇报线()
    {
        var ctx = Context(users: [User() with { ManagerExternalUserId = "boss" }],
            managerIds: new Dictionary<string, long> { ["boss"] = 900 });

        var decision = Assert.Single(await CreatePolicy().DecideAsync(ctx));

        Assert.Equal(900, decision.ManagerLocalId);
    }

    [Fact]
    public async Task 批量查重应只调用一次查询接口()
    {
        var queries = Substitute.For<IOrgAccountQueries>();
        queries.ListExistingUserNamesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        queries.ListExistingNickNamesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        queries.ListExistingEmployeeNosAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns([]);

        await new OrgSyncAccountPolicy(queries).DecideAsync(Context(
            users: [User("e1", "a"), User("e2", "b")]));

        await queries.Received(1).ListExistingUserNamesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
        await queries.Received(1).ListExistingNickNamesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
        await queries.Received(1).ListExistingEmployeeNosAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 合成账号名应只含合法字符且不超长且可重复()
    {
        var first = OrgSyncAccountPolicy.SynthesizeUserName("feishu", "AB-CD:1234567890");
        var second = OrgSyncAccountPolicy.SynthesizeUserName("feishu", "AB-CD:1234567890");

        Assert.Matches("^[a-z0-9_]+$", first);
        Assert.True(first.Length <= 30);
        Assert.Equal(first, second);
    }
}
