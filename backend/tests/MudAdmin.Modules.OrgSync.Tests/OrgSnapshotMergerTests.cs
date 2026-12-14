using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Application.Ports;

namespace MudAdmin.Modules.OrgSync.Tests;

/// <summary>快照归并用例：跨页/跨部门重复的外部对象按外部 id 收敛，避免指纹与绑定统计抖动。</summary>
public sealed class OrgSnapshotMergerTests
{
    private static OrgDeptNode Dept(string externalId, string? parent = null) => new(
        externalId, parent, $"部门{externalId}", 0, null, null, null, true);

    private static OrgUserNode User(string externalId, string[] depts, string? primary = null) => new(
        externalId, null, "u", "昵称", null, null, null, null, null, depts, null, true, false, primary);

    [Fact]
    public void 部门应按外部标识去重且保留首次出现()
    {
        var merged = OrgSnapshotMerger.MergeDepts(
            [Dept("d1"), Dept("d2"), Dept("d1"), Dept("")]);

        Assert.Equal(["d1", "d2"], merged.Select(d => d.ExternalDeptId));
    }

    [Fact]
    public void 用户应合并跨部门归属并保持首见顺序()
    {
        var merged = OrgSnapshotMerger.MergeUsers(
        [
            User("e1", ["d1"], "d1"),
            User("e2", ["d3"]),
            User("e1", ["d2", "d1"], "d2"),
            User("", ["d9"])
        ]);

        Assert.Equal(["e1", "e2"], merged.Select(u => u.ExternalUserId));

        var first = merged[0];
        Assert.Equal(["d1", "d2"], first.DeptExternalIds);
        // 已有主部门不被后到的重复记录覆盖
        Assert.Equal("d1", first.PrimaryDeptExternalId);
    }

    [Fact]
    public void 后到记录可补全缺失主部门()
    {
        var merged = OrgSnapshotMerger.MergeUsers(
        [
            User("e1", ["d1"]),
            User("e1", ["d1"], "d1")
        ]);

        Assert.Equal("d1", merged[0].PrimaryDeptExternalId);
    }
}
