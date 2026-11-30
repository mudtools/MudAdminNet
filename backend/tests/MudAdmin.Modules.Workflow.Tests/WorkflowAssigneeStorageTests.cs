using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>办理人存储标识规则（对应源 TaskAssigneeEnum.parseStorageId / HandlerFunDto.setStorageId）</summary>
public class WorkflowAssigneeStorageTests
{
    [Theory]
    [InlineData("role:12", WorkflowAssigneeType.Role, "12")]
    [InlineData("dept:34", WorkflowAssigneeType.Dept, "34")]
    [InlineData("post:56", WorkflowAssigneeType.Post, "56")]
    [InlineData("789", WorkflowAssigneeType.User, "789")]
    [InlineData("formUser:formData.approver", WorkflowAssigneeType.FormUser, "formData.approver")]
    [InlineData("formDept:formData.deptIds", WorkflowAssigneeType.FormDept, "formData.deptIds")]
    [InlineData("${handler}", WorkflowAssigneeType.Spel, "${handler}")]
    [InlineData("#{@user.evalVar(#handler)}", WorkflowAssigneeType.Spel, "#{@user.evalVar(#handler)}")]
    public void 解析存储标识(string storageId, WorkflowAssigneeType expectedType, string expectedKey)
    {
        var parsed = WorkflowAssigneeStorage.Parse(storageId);

        Assert.NotNull(parsed);
        Assert.Equal(expectedType, parsed!.Value.Type);
        Assert.Equal(expectedKey, parsed.Value.Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void 空标识解析为空(string? storageId)
        => Assert.Null(WorkflowAssigneeStorage.Parse(storageId));

    [Fact]
    public void 拼装存储标识_用户仅保留主键()
        => Assert.Equal("42", WorkflowAssigneeStorage.Build(WorkflowAssigneeType.User, 42));

    [Fact]
    public void 拼装存储标识_角色部门岗位带前缀()
    {
        Assert.Equal("role:42", WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Role, 42));
        Assert.Equal("dept:42", WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Dept, 42));
        Assert.Equal("post:42", WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Post, 42));
    }

    [Fact]
    public void 拼装与解析应可往返()
    {
        foreach (var type in new[]
                 {
                     WorkflowAssigneeType.User, WorkflowAssigneeType.Role, WorkflowAssigneeType.Dept,
                     WorkflowAssigneeType.Post
                 })
        {
            var storageId = WorkflowAssigneeStorage.Build(type, 7);
            var parsed = WorkflowAssigneeStorage.Parse(storageId);

            Assert.NotNull(parsed);
            Assert.Equal(type, parsed!.Value.Type);
            Assert.Equal("7", parsed.Value.Key);
        }
    }

    [Fact]
    public void 页签顺序应与源端一致()
        => Assert.Equal(["用户", "角色", "部门", "岗位", "SpEL表达式"], WorkflowAssigneeStorage.HandlerTypes);
}
