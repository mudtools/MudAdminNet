namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 业务只读工具（docs/ai-assistant-remediation-plan.md E-4）：
/// 只查询系统目录/字典等只读端口，结果统一为 JSON 文本供模型消费；
/// <b>写操作永不挂载为工具</b>。实现见 <c>MudAdmin.Ai.AiBusinessToolService</c>。
/// </summary>
public interface IAiBusinessToolService
{
    /// <summary>部门树（id/名称/子节点）</summary>
    Task<string> GetDepartmentTreeJsonAsync(CancellationToken ct = default);

    /// <summary>按昵称/账号搜索系统用户（最多 <paramref name="limit"/> 条）</summary>
    Task<string> SearchUsersJsonAsync(string? keyword, int limit = 5, CancellationToken ct = default);

    /// <summary>按字典类型取键值对（value → label）</summary>
    Task<string> GetDictItemsJsonAsync(string dictType, CancellationToken ct = default);
}
