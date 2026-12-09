using MudAdmin.Api.Contracts.Security.ResourceAuthorization;

namespace MudAdmin.Modules.AiKnowledge.Application.AccessControl;

/// <summary>AI 知识库资源授权描述符：list/detail/文档子资源均按同一可见性判定。</summary>
public static class AiKnowledgeResourceAccess
{
    public const string ResourceType = "ai:knowledge";

    public const long QueryBit = 1L << 0;
    public const long ReadBit = 1L << 1;
    public const long EditBit = 1L << 2;
    public const long ManageBit = 1L << 3;

    public static readonly ResourceAccessDescriptor Descriptor = new(
        ResourceType,
        "AI 知识库",
        [
            new ResourceActionDescriptor(QueryBit, "query", "查询", ResourceActionFallback.DataScope),
            new ResourceActionDescriptor(ReadBit, "read", "读取原文", ResourceActionFallback.DataScope),
            new ResourceActionDescriptor(EditBit, "edit", "维护文档", ResourceActionFallback.None),
            new ResourceActionDescriptor(ManageBit, "manage", "管理知识库", ResourceActionFallback.None)
        ],
        [ResourceGrantSubjects.User, ResourceGrantSubjects.Dept, ResourceGrantSubjects.Role],
        ResourceGrantMode.Additive,
        ResourceDeptMatch.SelfAndAncestors,
        OwnerBypass: true,
        SupportsInheritance: false,
        ManagePermissionCode: "ai:knowledge:permission:set");
}
