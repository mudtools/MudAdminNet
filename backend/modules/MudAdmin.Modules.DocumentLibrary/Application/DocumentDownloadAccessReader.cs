using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Modules.DocumentLibrary.Application;

/// <summary>
/// 文档下载能力端口实现：与 <c>DocumentController.Download</c> 完全同权。
/// <para>
/// 必须先判功能权限码再判资源位：资源位的部门范围兜底以"用户有文档参与角色"为前提，
/// 只做 ACL 会让缺功能码的用户凭知识库授权下载到他人文档的原文。
/// </para>
/// </summary>
public sealed class DocumentDownloadAccessReader(
    ICurrentUser currentUser,
    IDocumentAccessChecker accessChecker) : IDocumentDownloadAccessReader
{
    /// <summary>文档下载功能权限码（与文档中心下载端点一致）</summary>
    private const string DownloadPermission = "document:document:download";

    public async Task<IReadOnlySet<long>> GetDownloadableIdsAsync(IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default)
    {
        if (documentIds.Count == 0)
        {
            return new HashSet<long>();
        }
        var user = currentUser.LoginUser;
        if (user?.UserId is null)
        {
            return new HashSet<long>();
        }
        // 超管 *:*:* 由 PermissionChecker 放行；缺功能码一律不计入（不抛异常，交由调用方统一转"无权限"）。
        if (!PermissionChecker.HasAnyPermission(user.MenuPermission, [DownloadPermission]))
        {
            return new HashSet<long>();
        }

        var ids = documentIds.Distinct().ToArray();
        // 资源位与文档中心下载同源：Published 叠加部门范围；Draft/Archived 只认所有者或显式 Download 授权；
        // 回收站（del_flag=1）默认排除。
        var visible = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.Download, ct: ct);
        return (await visible.Where(a => ids.Contains(a.Id)).ToListAsync(a => a.Id, ct)).ToHashSet();
    }
}
