using System.Security.Cryptography;
using System.Text;

using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Dtos;

namespace MudAdmin.Modules.OrgSync.Application;

/// <summary>
/// 同步指纹（纯函数）：参与同步字段的稳定哈希，是「二次同步 0 变更」的唯一判据。
/// 只纳入业务字段，不含审计列，避免 update_time 抖动造成无意义更新。
/// </summary>
public static class OrgSyncFingerprints
{
    /// <summary>计算部门指纹（含父部门：换父必须被识别为变更）</summary>
    public static string OfDept(OrgDeptNode node, string? parentExternalDeptId)
    {
        var raw = string.Join('|', "dept", node.Name, node.OrderNum.ToString(),
            parentExternalDeptId ?? string.Empty,
            node.LeaderExternalUserId ?? string.Empty, node.Enabled ? '1' : '0');
        return Hash(raw);
    }

    /// <summary>计算用户指纹（认领决策后的最终字段）</summary>
    public static string OfUser(OrgUserDecision decision)
    {
        var node = decision.Node;
        var deptIds = string.Join(',', decision.DeptIds.OrderBy(id => id));
        var raw = string.Join('|', "user", node.UserName, node.NickName, node.EmployeeNo ?? string.Empty,
            node.Email ?? string.Empty, node.PhoneNumber ?? string.Empty, node.Gender ?? string.Empty,
            node.AvatarUrl ?? string.Empty, $"primary={decision.PrimaryDeptId}", deptIds,
            decision.ManagerLocalId?.ToString() ?? string.Empty,
            node.Enabled ? '1' : '0', node.RemovedInSource ? '1' : '0');
        return Hash(raw);
    }

    private static string Hash(string raw)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        var builder = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes)
        {
            builder.Append(b.ToString("x2"));
        }

        return builder.ToString();
    }
}
