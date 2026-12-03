using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.DocumentLibrary.Domain;

namespace MudAdmin.Modules.DocumentLibrary.Application;

/// <summary>文档资源授权描述符与动作位映射（document_* 权限码保持不变）。</summary>
public static class DocumentResourceAccess
{
    public const string ResourceType = "document";

    public const long ViewBit = 1L << 0;
    public const long DownloadBit = 1L << 1;
    public const long EditBit = 1L << 2;
    public const long DeleteBit = 1L << 3;
    public const long ShareBit = 1L << 4;

    public static readonly ResourceAccessDescriptor Descriptor = new(
        ResourceType,
        "文档",
        [
            new ResourceActionDescriptor(ViewBit, "view", "查看", ResourceActionFallback.DataScope),
            new ResourceActionDescriptor(DownloadBit, "download", "下载", ResourceActionFallback.DataScope),
            new ResourceActionDescriptor(EditBit, "edit", "编辑", ResourceActionFallback.None),
            new ResourceActionDescriptor(DeleteBit, "delete", "删除", ResourceActionFallback.None),
            new ResourceActionDescriptor(ShareBit, "share", "分享", ResourceActionFallback.None)
        ],
        [ResourceGrantSubjects.User, ResourceGrantSubjects.Dept, ResourceGrantSubjects.Role],
        ResourceGrantMode.Additive,
        ResourceDeptMatch.SelfAndAncestors,
        OwnerBypass: true,
        SupportsInheritance: false,
        ManagePermissionCode: "document:permission:set");

    /// <summary>发布/归档沿用“编辑”动作位，与迁移前 ACL 矩阵一致。</summary>
    public static long ToActionBit(string action) => action switch
    {
        DocumentActions.View => ViewBit,
        DocumentActions.Download => DownloadBit,
        DocumentActions.Edit or DocumentActions.Publish or DocumentActions.Archive => EditBit,
        DocumentActions.Delete => DeleteBit,
        DocumentActions.Share => ShareBit,
        _ => 0
    };

    public static bool IsReadAction(string action) => action is DocumentActions.View or DocumentActions.Download;
}
