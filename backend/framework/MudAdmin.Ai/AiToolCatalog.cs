using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai;

/// <summary>
/// AI 工具目录（docs/ai-assistant-remediation-plan.md ADR-13）：
/// 把「内置无害 AIFunction」「业务只读工具」「外部 MCP 工具」归一为同一份清单，
/// 并在<b>此一处</b>完成可见性过滤——<c>MafAiChatClient</c> 与 <c>AiRuntimeInfoProvider</c> 共用，
/// 避免两处各拼一次工具集导致口径漂移。
/// <para>
/// 可见性规则：内置无害工具与 MCP 工具对登录用户恒可见；业务工具默认拒绝，超管旁路，
/// 其余按 <c>sys_ai_tool_grant</c> 的角色授权命中。
/// </para>
/// </summary>
public sealed class AiToolCatalog : IAiToolCatalog
{
    /// <summary>工具名：部门树</summary>
    public const string DepartmentTreeToolName = "get_department_tree";

    /// <summary>工具名：搜索系统用户</summary>
    public const string SearchUsersToolName = "search_system_users";

    /// <summary>工具名：字典项</summary>
    public const string DictItemsToolName = "get_dict_items";

    private static readonly IReadOnlySet<string> EmptyGranted = new HashSet<string>(StringComparer.Ordinal);

    private readonly IEnumerable<AIFunction> _builtinFunctions;
    private readonly IMcpClientToolSource _mcpToolSource;
    private readonly IAiToolGrantProvider _grantProvider;
    private readonly IReadOnlyList<AiToolFunction> _businessTools;

    public AiToolCatalog(
        IEnumerable<AIFunction> builtinFunctions,
        IMcpClientToolSource mcpToolSource,
        IAiBusinessToolService businessToolService,
        IAiToolGrantProvider grantProvider)
    {
        _builtinFunctions = builtinFunctions;
        _mcpToolSource = mcpToolSource;
        _grantProvider = grantProvider;

        // 业务工具只登记在目录内部：不进入 API 的 IEnumerable<AIFunction>，
        // 从而不会被 MCP 服务端无条件暴露（MCP 通道没有角色授权语义）。
        _businessTools =
        [
            new AiToolFunction(
                AIFunctionFactory.Create((Func<CancellationToken, Task<string>>)businessToolService
                    .GetDepartmentTreeJsonAsync, DepartmentTreeToolName,
                    "查询系统部门树（部门 id、名称与上下级关系），可用于回答组织架构相关问题"),
                RequiresGrant: true),
            new AiToolFunction(
                AIFunctionFactory.Create((Func<string?, int, CancellationToken, Task<string>>)businessToolService
                    .SearchUsersJsonAsync, SearchUsersToolName,
                    "按昵称或账号搜索系统用户（最多 20 条），返回用户 id、账号与昵称"),
                RequiresGrant: true),
            new AiToolFunction(
                AIFunctionFactory.Create((Func<string, CancellationToken, Task<string>>)businessToolService
                    .GetDictItemsJsonAsync, DictItemsToolName,
                    "按字典类型查询系统字典项（如 sys_user_sex），返回键值与标签，用于解释枚举含义"),
                RequiresGrant: true),
        ];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiToolDescriptor>> ListAsync(CancellationToken ct = default)
    {
        var entries = await CollectAsync(null, ct);
        return entries.Select(entry => entry.Descriptor).ToList();
    }

    /// <summary>当前用户可见工具的实际函数（超管全量；业务工具按角色授权）</summary>
    public Task<IReadOnlyList<AIFunction>> GetVisibleFunctionsAsync(bool isSuperAdmin,
        IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
        => GetVisibleFunctionsAsync(isSuperAdmin, roleIds, null, ct);

    /// <summary>按已发布智能体快照裁剪工具，再执行当前用户授权过滤。</summary>
    public async Task<IReadOnlyList<AIFunction>> GetVisibleFunctionsAsync(bool isSuperAdmin,
        IReadOnlyCollection<long> roleIds, AiAgentSkillsConfig? skills, CancellationToken ct = default)
    {
        var entries = await FilterAsync(isSuperAdmin, roleIds, skills, ct);
        return entries.Select(entry => entry.Function).ToList();
    }

    /// <summary>当前用户可见工具名（与 <see cref="GetVisibleFunctionsAsync"/> 完全同口径）</summary>
    public Task<IReadOnlyList<string>> GetVisibleNamesAsync(bool isSuperAdmin,
        IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
        => GetVisibleNamesAsync(isSuperAdmin, roleIds, null, ct);

    /// <summary>按已发布智能体快照裁剪后的可见工具名。</summary>
    public async Task<IReadOnlyList<string>> GetVisibleNamesAsync(bool isSuperAdmin,
        IReadOnlyCollection<long> roleIds, AiAgentSkillsConfig? skills, CancellationToken ct = default)
    {
        var entries = await FilterAsync(isSuperAdmin, roleIds, skills, ct);
        return entries.Select(entry => entry.Descriptor.Name).ToList();
    }

    private async Task<IReadOnlyList<AiToolEntry>> FilterAsync(bool isSuperAdmin,
        IReadOnlyCollection<long> roleIds, AiAgentSkillsConfig? skills, CancellationToken ct)
    {
        var entries = await CollectAsync(skills, ct);
        if (isSuperAdmin)
        {
            return entries;
        }

        var granted = roleIds.Count == 0
            ? EmptyGranted
            : await _grantProvider.GetGrantedToolNamesAsync(roleIds, ct);
        return entries
            .Where(entry => !entry.Descriptor.RequiresGrant || granted.Contains(entry.Descriptor.Name))
            .ToList();
    }

    /// <summary>合并三类工具：同名以先出现者为准（内置 → 业务 → MCP），避免模型收到重复定义</summary>
    private async Task<IReadOnlyList<AiToolEntry>> CollectAsync(AiAgentSkillsConfig? skills,
        CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<AiToolEntry>();
        var selectedNames = skills is null
            ? null
            : skills.ToolNames?.ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);

        foreach (var function in _builtinFunctions)
        {
            if ((selectedNames is null || selectedNames.Contains(function.Name)) && seen.Add(function.Name))
            {
                entries.Add(new AiToolEntry(
                    new AiToolDescriptor(function.Name, function.Description ?? string.Empty, "内置", RequiresGrant: false),
                    function));
            }
        }

        foreach (var tool in _businessTools)
        {
            if ((selectedNames is null || selectedNames.Contains(tool.Function.Name)) && seen.Add(tool.Function.Name))
            {
                entries.Add(new AiToolEntry(
                    new AiToolDescriptor(tool.Function.Name, tool.Function.Description ?? string.Empty, "业务",
                        tool.RequiresGrant),
                    tool.Function));
            }
        }

        if (skills is null)
        {
            foreach (var function in await _mcpToolSource.GetToolsAsync(ct))
            {
                if (seen.Add(function.Name))
                {
                    entries.Add(new AiToolEntry(
                        new AiToolDescriptor(function.Name, function.Description ?? string.Empty, "MCP", RequiresGrant: false),
                        function));
                }
            }
        }
        else if (skills.McpServerIds is { Count: > 0 } serverIds)
        {
            var selectedServers = serverIds.ToHashSet(StringComparer.Ordinal);
            foreach (var group in await _mcpToolSource.GetToolsByServerAsync(ct))
            {
                if (!selectedServers.Contains(group.ServerName))
                {
                    continue;
                }

                foreach (var function in group.Tools)
                {
                    if (seen.Add(function.Name))
                    {
                        entries.Add(new AiToolEntry(
                            new AiToolDescriptor(function.Name, function.Description ?? string.Empty, "MCP",
                                RequiresGrant: false),
                            function));
                    }
                }
            }
        }

        return entries;
    }

    private sealed record AiToolFunction(AIFunction Function, bool RequiresGrant);

    private sealed record AiToolEntry(AiToolDescriptor Descriptor, AIFunction Function);
}
