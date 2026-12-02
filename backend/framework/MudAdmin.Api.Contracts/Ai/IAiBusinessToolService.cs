namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 业务只读工具（docs/ai-assistant-remediation-plan.md E-4）：
/// 只查询系统目录/字典等只读端口，结果统一为 JSON 文本供模型消费；
/// <b>写操作永不挂载为工具</b>。实现见 <c>MudAdmin.Ai.AiBusinessToolService</c>。
/// <para>
/// 组织类查询（部门树/用户搜索）<b>必须按当前登录用户数据范围裁剪</b>
/// （docs/ai-dialog-multiclient-enhancement-plan.md D3）：对话入口面向全体使用者，
/// 未裁剪会把 sys_user/sys_dept 全量喂给模型。
/// </para>
/// </summary>
public interface IAiBusinessToolService
{
    /// <summary>部门树（id/名称/子节点；按当前用户数据范围裁剪）</summary>
    Task<string> GetDepartmentTreeJsonAsync(CancellationToken ct = default);

    /// <summary>按昵称/账号搜索系统用户（最多 <paramref name="limit"/> 条）</summary>
    Task<string> SearchUsersJsonAsync(string? keyword, int limit = 5, CancellationToken ct = default);

    /// <summary>按字典类型取键值对（value → label）</summary>
    Task<string> GetDictItemsJsonAsync(string dictType, CancellationToken ct = default);
}
