using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.AI.Tools;
using MudAdmin.Application.AI;
using MudAdmin.Application.AI.Ports;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.Api.AI;

/// <summary>
/// 工具授权命令处理器：工具是否存在/是否需授权由 Web 宿主装配的运行时目录裁决，
/// 执行端不引入管理工具目录。
/// </summary>
public sealed class SaveAiToolGrantCommandHandler(IAiToolCatalog catalog, IAiToolGrantProvider grants)
    : ICommandHandler<SaveAiToolGrantCommand, bool>
{
    public async ValueTask<bool> Handle(SaveAiToolGrantCommand command, CancellationToken cancellationToken)
    {
        var toolKey = command.ToolKey?.Trim();
        if (string.IsNullOrEmpty(toolKey))
        {
            throw new DomainException("工具授权键不能为空");
        }

        var tool = (await catalog.ListAsync(cancellationToken))
            .FirstOrDefault(item => string.Equals(item.ToolKey, toolKey, StringComparison.Ordinal));
        if (tool is null)
        {
            throw new ServiceException("工具不存在或已下线");
        }

        if (!tool.RequiresGrant)
        {
            throw new ServiceException("内置工具对所有登录用户开放，无需授权");
        }

        var roleIds = (command.RoleIds ?? [])
            .Where(roleId => roleId > 0)
            .Distinct()
            .ToArray();
        await grants.ReplaceAsync(tool.ToolKey, roleIds, cancellationToken);
        return true;
    }
}

/// <summary>
/// 工具清单读模型（GET /ai/tool/list）：工具元数据来自运行时目录，
/// 授权行来自 sys_ai_tool_authorization，角色选项由只读目录端口提供（前端无需角色查询权限）。
/// </summary>
public sealed class GetAiToolListQueryHandler(
    IAiToolCatalog catalog,
    IAiToolGrantProvider grants,
    ISystemDirectory directory) : IQueryHandler<GetAiToolListQuery, AiToolListResult>
{
    /// <summary>角色选项上限（管理端一次选择足够，防止大租户全表拉取）</summary>
    private const int RolePageSize = 200;

    public async ValueTask<AiToolListResult> Handle(GetAiToolListQuery query, CancellationToken cancellationToken)
    {
        var tools = await catalog.ListAsync(cancellationToken);
        var grantRows = await grants.ListAsync(cancellationToken);
        var roles = await directory.ListRolesAsync(null, null, 1, RolePageSize, cancellationToken);

        var rolesByTool = grantRows
            .GroupBy(row => row.ToolKey, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<long>)group.Select(row => row.RoleId).Distinct().OrderBy(id => id).ToList(),
                StringComparer.Ordinal);

        var items = tools
            .Select(tool => new AiToolItem(tool.Name, tool.DisplayName, tool.Description, tool.Source, tool.ToolKey,
                tool.RequiresGrant,
                rolesByTool.TryGetValue(tool.ToolKey, out var roleIds) ? roleIds : Array.Empty<long>()))
            .ToList();

        var roleOptions = roles.Items
            .Select(role => new AiToolRoleOption(role.Id, role.Name ?? string.Empty))
            .ToList();

        return new AiToolListResult(items, roleOptions);
    }
}

/// <summary>
/// 编排可选工具候选（GET /ai/tool/options）：按当前用户运行期可见性（含角色授权）解析后，
/// 剔除 mcp/agent/skill 前缀与单轮工具数预算截断，只返回普通工具描述符。
/// </summary>
public sealed class GetAiToolOptionsQueryHandler(
    AiToolCatalog catalog,
    ICurrentUser currentUser) : IQueryHandler<GetAiToolOptionsQuery, AiToolOptionListResult>
{
    public async ValueTask<AiToolOptionListResult> Handle(GetAiToolOptionsQuery query, CancellationToken cancellationToken)
    {
        var roleIds = currentUser.LoginUser?.Roles.Select(role => role.RoleId).Distinct().ToArray() ?? [];
        var request = new AiTurnToolsetRequest(currentUser.IsAdmin, roleIds, Skills: null,
            ExcludeWriteTools: false, SkillRefs: null, SubAgents: [], SubContext: null, SubAgentInvoker: null,
            TurnScope: null);
        var descriptors = await catalog.ListVisibleAsync(request, applyBudget: false, cancellationToken);

        var items = descriptors
            .Where(descriptor => AiToolKeys.IsNormalToolKey(descriptor.ToolKey))
            .GroupBy(descriptor => descriptor.Name, StringComparer.Ordinal)
            .Select(group => group.First())
            .Select(tool => new AiToolOptionItem(tool.Name, tool.DisplayName, tool.Description,
                tool.Source, tool.RequiresGrant, tool.WritesData))
            .ToList();
        return new AiToolOptionListResult(items);
    }
}
