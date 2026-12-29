using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 组织类办理人（审批人矩阵）：直属上级、部门负责人与逐级审批的解析规则。
/// 覆盖 manager 回退、部门链路、汇报线、剔除发起人（允许自审）与保存期语法校验。
/// </summary>
public class WorkflowAssigneeOrgTests
{
    private const long Initiator = 100;
    private const long DeptId = 10;
    private const long ManagerId = 200;

    private static Dictionary<string, object?> Variables(long? deptId = DeptId) =>
        new(StringComparer.OrdinalIgnoreCase) { [WorkflowConstants.InitiatorDeptId] = deptId };

    private static ISystemDirectory Directory()
    {
        var directory = Substitute.For<ISystemDirectory>();
        // 部门链路：10（发起人部门）→ 20 → 30 → 40（根）
        directory.GetDeptChainAsync(DeptId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([10, 20, 30, 40]));
        directory.GetDeptLeaderIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(
                call.Arg<IReadOnlyCollection<long>>().Select(id => id + 1000).ToArray()));
        // 汇报线：100 → 200 → 300 → 400
        directory.GetUserManagerIdAsync(Initiator, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(200));
        directory.GetUserManagerIdAsync(200, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(300));
        directory.GetUserManagerIdAsync(300, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(400));
        directory.GetUserManagerIdAsync(400, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(null));
        directory.GetUserIdsByDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), true,
                Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(
                call.Arg<IReadOnlyCollection<long>>().SelectMany(id => new[] { id * 10, id * 10 + 1 }).ToArray()));
        return directory;
    }

    [Fact]
    public async Task manager_未配置直属上级时回退部门负责人()
    {
        var directory = Directory();
        directory.GetUserManagerIdAsync(Initiator, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(null));
        var service = new WorkflowAssigneeService(directory);

        var users = await service.ResolveAsync("manager", Initiator, Variables());

        Assert.Equal<long>([1010L], users);
    }

    [Fact]
    public async Task manager_有直属上级时取其本人()
    {
        var service = new WorkflowAssigneeService(Directory());

        var users = await service.ResolveAsync("manager", Initiator, Variables());

        Assert.Equal<long>([ManagerId], users);
    }

    [Fact]
    public async Task deptLeader_解析发起人部门负责人()
    {
        var service = new WorkflowAssigneeService(Directory());

        var users = await service.ResolveAsync("deptLeader", Initiator, Variables());

        Assert.Equal<long>([1010L], users);
    }

    [Fact]
    public async Task levelDept_取部门链路起止层级()
    {
        var service = new WorkflowAssigneeService(Directory());

        var users = await service.ResolveAsync("level:dept:2..3", Initiator, Variables());

        Assert.Equal<long>([1020L, 1030L], users);
    }

    [Fact]
    public async Task levelDept_不限层级到根()
    {
        var service = new WorkflowAssigneeService(Directory());

        var users = await service.ResolveAsync("level:dept:*", Initiator, Variables());

        Assert.Equal<long>([1010L, 1020L, 1030L, 1040L], users);
    }

    [Fact]
    public async Task levelManager_取汇报线第2级到顶()
    {
        var service = new WorkflowAssigneeService(Directory());

        var users = await service.ResolveAsync("level:manager:2..*", Initiator, Variables());

        Assert.Equal<long>([300L, 400L], users);
    }

    [Fact]
    public async Task 组织类办理人默认剔除发起人本人_允许自审时保留()
    {
        var directory = Directory();
        directory.GetUserManagerIdAsync(Initiator, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(Initiator));
        var service = new WorkflowAssigneeService(directory);

        await Assert.ThrowsAsync<DomainException>(() =>
            service.ResolveAsync("manager", Initiator, Variables()));

        var users = await service.ResolveAsync("manager", Initiator, Variables(), allowSelf: true);
        Assert.Equal<long>([Initiator], users);
    }

    [Fact]
    public async Task 显式用户不受剔除发起人影响()
    {
        var service = new WorkflowAssigneeService(Directory());

        var users = await service.ResolveAsync(Initiator.ToString(CultureInfo.InvariantCulture), Initiator, Variables());

        Assert.Equal<long>([Initiator], users);
    }

    [Theory]
    [InlineData("manager")]
    [InlineData("deptLeader")]
    [InlineData("level:dept:1..3")]
    [InlineData("level:dept:*")]
    [InlineData("level:manager:2..*")]
    [InlineData("role:1,dept:2,post:3")]
    [InlineData("formUser:formData.approver")]
    [InlineData("formDept:formData.deptIds")]
    [InlineData("${initiator}")]
    [InlineData("#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}")]
    public void Validate_接受合法标识(string flag) => WorkflowAssigneeStorage.Validate(flag);

    [Theory]
    [InlineData("level:dept:0..3")]
    [InlineData("level:dept:3..1")]
    [InlineData("level:dept:1..100")]
    [InlineData("level:dept:abc")]
    [InlineData("role:abc")]
    [InlineData("formUser:approver")]
    [InlineData("formUser:formData")]
    [InlineData("formDept:formData.")]
    [InlineData("nobody")]
    public void Validate_拒绝非法标识(string flag)
        => Assert.Throws<DomainException>(() => WorkflowAssigneeStorage.Validate(flag));

    [Fact]
    public async Task formUser_单值与多值字段展开为用户id()
    {
        var service = new WorkflowAssigneeService(Directory());
        var variables = new Dictionary<string, object?>
        {
            ["formData"] = new Dictionary<string, object?>
            {
                ["approver"] = 201,
                ["approvers"] = new List<object?> { "202", 203m }
            }
        };

        Assert.Equal<long>([201L], await service.ResolveAsync("formUser:formData.approver", Initiator,
            variables));
        Assert.Equal<long>([202L, 203L], await service.ResolveAsync("formUser:formData.approvers", Initiator,
            variables));
    }

    [Fact]
    public async Task formDept_多值部门字段展开为部门成员()
    {
        var service = new WorkflowAssigneeService(Directory());
        var variables = new Dictionary<string, object?>
        {
            ["formData"] = new Dictionary<string, object?>
            {
                ["deptIds"] = new List<object?> { 11, "12" }
            }
        };

        var users = await service.ResolveAsync("formDept:formData.deptIds", Initiator, variables);

        Assert.Equal<long>([110L, 111L, 120L, 121L], users);
    }

    [Fact]
    public async Task formUser_字段缺失时明确报错()
    {
        var service = new WorkflowAssigneeService(Directory());

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            service.ResolveAsync("formUser:formData.approver", Initiator, Variables()));

        Assert.Contains("未填写", error.Message);
    }

    [Fact]
    public void ParseLevel_支持单层与不限()
    {
        Assert.Equal(new WorkflowLevelRange(2, 2), WorkflowAssigneeStorage.ParseLevel("2"));
        Assert.Equal(new WorkflowLevelRange(1, null), WorkflowAssigneeStorage.ParseLevel("*"));
        Assert.Equal(new WorkflowLevelRange(2, null), WorkflowAssigneeStorage.ParseLevel("2..*"));
    }
}
