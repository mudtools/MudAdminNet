using System.Text.Encodings.Web;
using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;

namespace MudAdmin.Ai;

/// <summary>
/// 业务只读工具实现（docs/ai-assistant-remediation-plan.md E-4、
/// docs/ai-dialog-multiclient-enhancement-plan.md D3）：
/// 只查询 <see cref="ISystemDirectory"/> 与 <see cref="IDictService"/> 两个只读端口，
/// 不触达写模型、不返回敏感字段；结果统一为 JSON 文本。
/// <para>
/// 组织类数据一律走"按当前登录用户数据范围裁剪"的目录方法（<c>*Scoped*</c>）：
/// 工具是面向全体使用者的对话入口，不能把 sys_user/sys_dept 全量当成上下文；
/// 超管与未配置范围的角色仍得到全量，语义与后台列表页一致。
/// </para>
/// </summary>
public sealed class AiBusinessToolService(ISystemDirectory directory, IDictService dictService)
    : IAiBusinessToolService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// 数据范围解析使用的菜单权限码：取"AI 对话"自身的授权范围。
    /// 与 <see cref="DataPermission"/> 一致——权限码只决定参与计算的角色集合，不是接口门禁
    /// （接口门禁由控制器 <c>[RequirePermission("ai:chat:use")]</c> 承担）。
    /// </summary>
    private const string ChatPermission = "ai:chat:use";

    /// <summary>部门树最大展开深度（防止异常父子关系导致无限递归）</summary>
    private const int MaxDepth = 8;

    private const int MaxUserLimit = 20;

    public async Task<string> GetDepartmentTreeJsonAsync(CancellationToken ct = default)
    {
        var depts = await directory.GetScopedDeptsAsync(ChatPermission, ct);
        if (depts.Count == 0)
        {
            // 明确返回空而不是"看不见的错误"：模型据此回答"你的数据范围内没有部门"
            return JsonSerializer.Serialize(new { total = 0, nodes = Array.Empty<object>() }, SerializerOptions);
        }

        var ids = depts.Select(dept => dept.Id).ToHashSet();
        var byParent = depts
            .GroupBy(dept => dept.ParentId)
            .ToDictionary(group => group.Key,
                group => group.OrderBy(dept => dept.OrderNum).ThenBy(dept => dept.Id).ToList());

        // 根节点：parent=0 或父节点不在可见集合中（范围裁剪后子树顶端即根，避免整棵树消失）
        var roots = depts
            .Where(dept => dept.ParentId == 0 || !ids.Contains(dept.ParentId))
            .OrderBy(dept => dept.OrderNum)
            .ThenBy(dept => dept.Id)
            .Select(dept => BuildNode(dept, byParent, 0))
            .ToList();

        return JsonSerializer.Serialize(new { total = depts.Count, nodes = roots }, SerializerOptions);
    }

    public async Task<string> SearchUsersJsonAsync(string? keyword, int limit = 5,
        CancellationToken ct = default)
    {
        var size = Math.Clamp(limit, 1, MaxUserLimit);
        var page = await directory.ListUsersInScopeAsync(null, keyword, null, 1, size, ChatPermission, ct);
        var items = page.Items.Select(user => new { id = user.Id, code = user.Code, name = user.Name }).ToList();
        return JsonSerializer.Serialize(new { total = page.Total, items }, SerializerOptions);
    }

    public async Task<string> GetDictItemsJsonAsync(string dictType, CancellationToken ct = default)
    {
        var type = dictType?.Trim();
        if (string.IsNullOrEmpty(type))
        {
            throw new DomainException("字典类型不能为空");
        }

        // 字典是全局枚举，不含组织维度信息，无需数据范围裁剪
        var items = await dictService.GetAllDictAsync(type, ct);
        return JsonSerializer.Serialize(new
        {
            dictType = type,
            items = items.Select(pair => new { value = pair.Key, label = pair.Value }).ToList()
        }, SerializerOptions);
    }

    private static object BuildNode(DirectoryDept dept, IReadOnlyDictionary<long, List<DirectoryDept>> byParent, int depth)
    {
        var children = depth >= MaxDepth || !byParent.TryGetValue(dept.Id, out var childDepts)
            ? new List<object>()
            : childDepts.Select(child => BuildNode(child, byParent, depth + 1)).ToList();
        return new { id = dept.Id, name = dept.Name ?? string.Empty, children };
    }
}
