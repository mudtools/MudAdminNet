using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Dtos;

namespace MudAdmin.Modules.OrgSync.Tests;

/// <summary>计划器用例：部门拓扑排序、停用降级、用户分批与统计口径。</summary>
public sealed class OrgSyncPlannerTests
{
    private const string Source = "feishu:tenant-a";

    private static OrgDeptNode Dept(string externalId, string? parent, string name = "部门", int order = 0,
        bool enabled = true)
        => new(externalId, parent, name, order, null, null, null, enabled);

    private static OrgUserNode User(string externalId, string userName = "u1", bool removed = false)
        => new(externalId, null, userName, userName, null, null, null, null, null,
            ["dept-a"], null, Enabled: true, RemovedInSource: removed);

    private static OrgUserDecision Decision(OrgUserNode node, long? localId = null, bool skip = false,
        bool disable = false, params string[] warnings)
        => new(node, localId, 10, [10], null, Exists: localId.HasValue, Skip: skip, Disable: disable, warnings);

    private static OrgSyncPlanRequest Request(
        IReadOnlyList<OrgDeptNode>? depts = null,
        IReadOnlyList<OrgUserDecision>? users = null,
        int chunkSize = 20,
        bool dryRun = false,
        IReadOnlyDictionary<string, long>? bindings = null,
        IReadOnlyList<string>? boundDeptIds = null,
        IReadOnlyDictionary<long, int>? childCounts = null,
        IReadOnlyDictionary<long, int>? userCounts = null)
        => new(Source, dryRun, chunkSize, depts ?? [], users ?? [],
            bindings ?? new Dictionary<string, long>(), boundDeptIds ?? [],
            childCounts ?? new Dictionary<long, int>(), userCounts ?? new Dictionary<long, int>());

    [Fact]
    public void 空快照应产出空操作序列()
    {
        var plan = OrgSyncPlanner.Plan(Request());

        Assert.Empty(plan.Ops);
        Assert.Equal(Source, plan.Source);
        Assert.All(OrgSyncPlanner.CountKeys, key => Assert.Equal(0, plan.Counts[key]));
    }

    [Fact]
    public void 单个根部门应计为新建()
    {
        var plan = OrgSyncPlanner.Plan(Request([Dept("d1", null)]));

        var op = Assert.IsType<DeptUpsertOp>(Assert.Single(plan.Ops));
        Assert.Null(op.LocalDeptId);
        Assert.Equal("d1", op.ExternalDeptId);
        Assert.Equal(1, plan.Counts["dept_create"]);
    }

    [Fact]
    public void 父子部门应按深度先父后子排序()
    {
        var plan = OrgSyncPlanner.Plan(Request([Dept("child", "root"), Dept("root", null)]));

        var ops = plan.Ops.Cast<DeptUpsertOp>().ToList();
        Assert.Equal(["root", "child"], ops.Select(o => o.ExternalDeptId));
    }

    [Fact]
    public void 层级相同时按排序号稳定输出()
    {
        var plan = OrgSyncPlanner.Plan(Request([Dept("b", null, order: 2), Dept("a", null, order: 1)]));

        Assert.Equal(["a", "b"], plan.Ops.Cast<DeptUpsertOp>().Select(o => o.ExternalDeptId));
    }

    [Fact]
    public void 环形父引用不应死循环且仍产出操作()
    {
        var depts = new[] { Dept("a", "b"), Dept("b", "a") };
        var plan = OrgSyncPlanner.Plan(Request(depts));

        Assert.Equal(2, plan.Ops.Count);
    }

    [Fact]
    public void 已绑定部门应计为更新()
    {
        var plan = OrgSyncPlanner.Plan(Request([Dept("d1", null)],
            bindings: new Dictionary<string, long> { ["dept|d1"] = 100 }));

        var op = Assert.IsType<DeptUpsertOp>(Assert.Single(plan.Ops));
        Assert.Equal(100, op.LocalDeptId);
        Assert.Equal(1, plan.Counts["dept_update"]);
    }

    [Fact]
    public void 三方停用且已绑定应产出停用操作()
    {
        var plan = OrgSyncPlanner.Plan(Request([Dept("d1", null, enabled: false)],
            bindings: new Dictionary<string, long> { ["dept|d1"] = 100 }));

        var op = Assert.IsType<DeptDisableOp>(Assert.Single(plan.Ops));
        Assert.Equal(100, op.LocalDeptId);
        Assert.Equal(1, plan.Counts["dept_disable"]);
    }

    [Fact]
    public void 缺少外部id的部门应跳过并告警()
    {
        var plan = OrgSyncPlanner.Plan(Request([Dept("", null)]));

        Assert.Empty(plan.Ops);
        Assert.Equal(1, plan.Counts["skip"]);
        Assert.Contains(plan.Warnings, w => w.Contains("缺少外部 id"));
    }

    [Fact]
    public void 三方已删除且本地无子无用户应停用()
    {
        var plan = OrgSyncPlanner.Plan(Request([],
            bindings: new Dictionary<string, long> { ["dept|gone"] = 100 },
            boundDeptIds: ["gone"]));

        var op = Assert.IsType<DeptDisableOp>(Assert.Single(plan.Ops));
        Assert.Equal(100, op.LocalDeptId);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void 三方已删除但本地仍有归属应跳过(int childCount, int userCount)
    {
        var plan = OrgSyncPlanner.Plan(Request([],
            bindings: new Dictionary<string, long> { ["dept|gone"] = 100 },
            boundDeptIds: ["gone"],
            childCounts: new Dictionary<long, int> { [100] = childCount },
            userCounts: new Dictionary<long, int> { [100] = userCount }));

        Assert.Empty(plan.Ops);
        Assert.Equal(1, plan.Counts["skip"]);
        Assert.Contains(plan.Warnings, w => w.Contains("未停用"));
    }

    [Fact]
    public void 五个新用户应按批大小切成三批()
    {
        var users = Enumerable.Range(1, 5)
            .Select(i => Decision(User($"e{i}", $"u{i}")))
            .ToArray();

        var plan = OrgSyncPlanner.Plan(Request(users: users, chunkSize: 2));

        var batches = plan.Ops.Cast<UserBatchOp>().ToList();
        Assert.Equal(3, batches.Count);
        Assert.Equal([2, 2, 1], batches.Select(b => b.Items.Count));
        Assert.Equal(5, plan.Counts["user_create"]);
    }

    [Fact]
    public void 批大小越界应收敛到合法区间()
    {
        var users = Enumerable.Range(1, 3).Select(i => Decision(User($"e{i}", $"u{i}"))).ToArray();

        var small = OrgSyncPlanner.Plan(Request(users: users, chunkSize: 0));
        Assert.Equal(1, small.ChunkSize);
        Assert.Equal(3, small.Ops.Cast<UserBatchOp>().Count());

        var large = OrgSyncPlanner.Plan(Request(users: users, chunkSize: 500));
        Assert.Equal(200, large.ChunkSize);
        Assert.Single(large.Ops);
    }

    [Fact]
    public void 已有本地归属的决策应计为更新()
    {
        var plan = OrgSyncPlanner.Plan(Request(users:
        [
            Decision(User("e1", "u1"), localId: 1000)
        ]));

        Assert.Equal(1, plan.Counts["user_update"]);
    }

    [Fact]
    public void 跳过决策不进批且写入告警()
    {
        var plan = OrgSyncPlanner.Plan(Request(users:
        [
            Decision(User("e1", "u1"), skip: true, warnings: ["主部门未匹配"])
        ]));

        Assert.Empty(plan.Ops);
        Assert.Equal(1, plan.Counts["skip"]);
        Assert.Contains(plan.Warnings, w => w.Contains("主部门未匹配"));
    }

    [Fact]
    public void 三方离职且有本地归属应产出停用且不进批()
    {
        var plan = OrgSyncPlanner.Plan(Request(users:
        [
            Decision(User("e1", "u1", removed: true), localId: 1000, disable: true)
        ]));

        var op = Assert.IsType<UserDisableOp>(Assert.Single(plan.Ops));
        Assert.Equal(1000, op.LocalUserId);
        Assert.Equal(1, plan.Counts["user_disable"]);
        Assert.Equal(0, plan.Counts["user_update"]);
    }

    [Fact]
    public void 演练标记应透传且不影响计划内容()
    {
        var plan = OrgSyncPlanner.Plan(Request([Dept("d1", null)], dryRun: true));

        Assert.True(plan.DryRun);
        Assert.Single(plan.Ops);
    }

    [Fact]
    public void 同账号用户应按账号稳定排序()
    {
        var users = new[]
        {
            Decision(User("e2", "same")),
            Decision(User("e1", "same"))
        };

        var plan = OrgSyncPlanner.Plan(Request(users: users, chunkSize: 1));

        var batches = plan.Ops.Cast<UserBatchOp>().ToList();
        Assert.Equal(["e2", "e1"], batches.Select(b => b.Items[0].Node.ExternalUserId));
    }

    [Fact]
    public void 统计键集合应完整()
    {
        var plan = OrgSyncPlanner.Plan(Request());

        Assert.Equal(OrgSyncPlanner.CountKeys.OrderBy(k => k), plan.Counts.Keys.OrderBy(k => k));
    }
}
