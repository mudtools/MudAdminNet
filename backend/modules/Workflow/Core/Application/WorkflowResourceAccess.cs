using MudAdmin.Api.Contracts.Security.ResourceAuthorization;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>流程发起资源授权描述符：定义继承分类，分类不继承；动作位统一为 start。</summary>
public static class WorkflowResourceAccess
{
    public const string DefinitionType = "workflow:definition";
    public const string CategoryType = "workflow:category";

    public const long StartBit = 1L << 0;

    public static readonly ResourceAccessDescriptor Definition = new(
        DefinitionType,
        "流程定义",
        [new ResourceActionDescriptor(StartBit, "start", "发起", ResourceActionFallback.ModulePolicy)],
        [ResourceGrantSubjects.Everyone, ResourceGrantSubjects.User,
            ResourceGrantSubjects.Dept, ResourceGrantSubjects.Role],
        ResourceGrantMode.Restrictive,
        ResourceDeptMatch.SelfAndAncestors,
        OwnerBypass: false,
        SupportsInheritance: true,
        ManagePermissionCode: "workflow:definition:scope");

    public static readonly ResourceAccessDescriptor Category = new(
        CategoryType,
        "流程分类",
        [new ResourceActionDescriptor(StartBit, "start", "发起", ResourceActionFallback.ModulePolicy)],
        [ResourceGrantSubjects.Everyone, ResourceGrantSubjects.User,
            ResourceGrantSubjects.Dept, ResourceGrantSubjects.Role],
        ResourceGrantMode.Restrictive,
        ResourceDeptMatch.SelfAndAncestors,
        OwnerBypass: false,
        SupportsInheritance: false,
        ManagePermissionCode: "workflow:definition:scope");
}
