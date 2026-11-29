using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;

namespace MudAdmin.Ai;

/// <summary>
/// 业务只读工具实现（docs/ai-assistant-remediation-plan.md E-4）：
/// 只查询 <see cref="ISystemDirectory"/> 与 <see cref="IDictService"/> 两个只读端口，
/// 不触达写模型、不返回敏感字段；结果统一为 JSON 文本。
/// </summary>
public sealed class AiBusinessToolService(ISystemDirectory directory, IDictService dictService)
    : IAiBusinessToolService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>部门树最大展开深度（防止异常父子关系导致无限递归）</summary>
    private const int MaxDepth = 8;

    private const int MaxUserLimit = 20;

    public async Task<string> GetDepartmentTreeJsonAsync(CancellationToken ct = default)
    {
        var depts = await directory.GetDeptsAsync(ct);
        var ids = depts.Select(dept => dept.Id).ToHashSet();
        var byParent = depts
            .GroupBy(dept => dept.ParentId)
            .ToDictionary(group => group.Key,
                group => group.OrderBy(dept => dept.OrderNum).ThenBy(dept => dept.Id).ToList());

        // 根节点：parent=0 或父节点已不在目录中（避免异常数据导致整棵树消失）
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
        var page = await directory.ListUsersAsync(null, keyword, null, 1, size, ct);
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
