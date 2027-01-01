using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.AI.Tools;
using MudAdmin.Application.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Tools.Sources;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.AI;

/// <summary>
/// 工具授权命令处理器：工具是否存在/是否需授权由 Web 宿主装配的运行时目录裁决，
/// 执行端不引入管理工具目录。
/// </summary>
public sealed class SaveAiToolGrantCommandHandler(
    IAiToolCatalog catalog,
    IAiToolGrantProvider grants,
    ISystemDirectory directory)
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
        if (roleIds.Length > 0)
        {
            var enabledRoleIds = (await directory.GetEnabledRoleIdsAsync(roleIds, cancellationToken)).ToHashSet();
            if (roleIds.Any(roleId => !enabledRoleIds.Contains(roleId)))
            {
                throw new ServiceException("包含不存在或已停用的角色，请刷新后移除失效角色再保存");
            }
        }

        await grants.ReplaceAsync(tool.ToolKey, roleIds, cancellationToken);
        return true;
    }
}

/// <summary>
/// 批量差集授权处理器：校验工具准入与角色有效性后，交给仓储在默认事务内完成差集写入。
/// </summary>
public sealed partial class ApplyAiToolGrantDeltaCommandHandler(
    IAiToolCatalog catalog,
    IAiToolGrantProvider grants,
    ISystemDirectory directory,
    ILogger<ApplyAiToolGrantDeltaCommandHandler> logger)
    : ICommandHandler<ApplyAiToolGrantDeltaCommand, AiToolGrantDeltaResult>
{
    private const int MaxToolsPerBatch = 100;
    private const int MaxRoleIdsPerItem = 200;
    private const int MaxTotalRowsPerBatch = 10000;

    public async ValueTask<AiToolGrantDeltaResult> Handle(ApplyAiToolGrantDeltaCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Items is null || command.Items.Count == 0)
        {
            throw new ServiceException("批量授权内容不能为空");
        }

        var (toolOrder, merged) = MergeItems(command.Items);
        if (merged.Count > MaxToolsPerBatch)
        {
            throw new ServiceException("单次批量最多处理 100 个工具，请分批提交");
        }

        var deltas = new List<AiToolGrantDelta>(toolOrder.Count);
        var totalRows = 0;
        foreach (var toolKey in toolOrder)
        {
            var (addSet, removeSet) = merged[toolKey];
            var netAdd = addSet.Except(removeSet).ToArray();
            var netRemove = removeSet.ToArray();
            if (netAdd.Length > MaxRoleIdsPerItem || netRemove.Length > MaxRoleIdsPerItem)
            {
                throw new ServiceException("批量操作数量超出上限，请分批提交");
            }

            totalRows += netAdd.Length + netRemove.Length;
            if (totalRows > MaxTotalRowsPerBatch)
            {
                throw new ServiceException("批量操作数量超出上限，请分批提交");
            }

            deltas.Add(new AiToolGrantDelta(toolKey, netAdd, netRemove));
        }

        var toolByKey = (await catalog.ListAsync(cancellationToken))
            .GroupBy(tool => tool.ToolKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        foreach (var toolKey in toolOrder)
        {
            if (!toolByKey.TryGetValue(toolKey, out var tool))
            {
                throw new ServiceException("工具不存在或已下线");
            }

            if (!tool.RequiresGrant)
            {
                throw new ServiceException("内置工具对所有登录用户开放，无需授权");
            }
        }

        var addRoleIds = deltas.SelectMany(delta => delta.AddRoleIds).Distinct().ToArray();
        if (addRoleIds.Length > 0)
        {
            var enabledRoleIds = (await directory.GetEnabledRoleIdsAsync(addRoleIds, cancellationToken)).ToHashSet();
            if (addRoleIds.Any(roleId => !enabledRoleIds.Contains(roleId)))
            {
                throw new ServiceException("包含不存在或已停用的角色，请刷新后重试");
            }
        }

        var summary = await grants.ApplyDeltasAsync(deltas, cancellationToken);
        Log.GrantDeltaApplied(logger, summary.ChangedToolCount, summary.AddedCount, summary.RemovedCount);
        return new AiToolGrantDeltaResult(summary.ChangedToolCount, summary.AddedCount, summary.RemovedCount);
    }

    private static (List<string> ToolOrder, Dictionary<string, (HashSet<long> Add, HashSet<long> Remove)> Merged)
        MergeItems(IReadOnlyList<AiToolGrantDeltaItem> items)
    {
        var toolOrder = new List<string>();
        var merged = new Dictionary<string, (HashSet<long> Add, HashSet<long> Remove)>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item is null)
            {
                throw new ServiceException("批量授权条目不能为空");
            }

            var toolKey = SysAiToolGrant.NormalizeToolKey(item.ToolKey);
            var addSet = ToRoleSet(item.AddRoleIds);
            var removeSet = ToRoleSet(item.RemoveRoleIds);
            if (addSet.Overlaps(removeSet))
            {
                throw new ServiceException("同一工具的新增与移除角色不能重复，请提交净差");
            }

            if (!merged.TryGetValue(toolKey, out var bucket))
            {
                bucket = (new HashSet<long>(), new HashSet<long>());
                merged[toolKey] = bucket;
                toolOrder.Add(toolKey);
            }

            bucket.Add.UnionWith(addSet);
            bucket.Remove.UnionWith(removeSet);
            if (bucket.Add.Overlaps(bucket.Remove))
            {
                throw new ServiceException("同一工具的新增与移除角色不能重复，请提交净差");
            }
        }

        return (toolOrder, merged);
    }

    private static HashSet<long> ToRoleSet(IReadOnlyList<long>? roleIds)
    {
        var result = new HashSet<long>();
        if (roleIds is null)
        {
            return result;
        }

        if (roleIds.Count > MaxRoleIdsPerItem)
        {
            throw new ServiceException("批量操作数量超出上限，请分批提交");
        }

        foreach (var roleId in roleIds)
        {
            if (roleId <= 0)
            {
                throw new ServiceException("角色 ID 必须大于 0");
            }

            result.Add(roleId);
        }

        return result;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "批量调整工具授权完成：变更工具 {ChangedToolCount} 个，新增 {AddedCount} 行，移除 {RemovedCount} 行")]
        public static partial void GrantDeltaApplied(ILogger logger, int changedToolCount, int addedCount,
            int removedCount);
    }
}

/// <summary>
/// 工具清单读模型（GET /ai/tool/list）：工具元数据来自运行时目录，
/// 授权行来自 sys_ai_tool_authorization，角色状态由只读目录端口批量解析（前端无需角色查询权限）。
/// </summary>
public sealed class GetAiToolListQueryHandler(
    IAiToolCatalog catalog,
    IAiToolGrantProvider grants,
    ISystemDirectory directory) : IQueryHandler<GetAiToolListQuery, AiToolListResult>
{
    public async ValueTask<AiToolListResult> Handle(GetAiToolListQuery query, CancellationToken cancellationToken)
    {
        var tools = await catalog.ListAsync(cancellationToken);
        var grantRows = await grants.ListAsync(cancellationToken);
        var rolesByTool = grantRows
            .GroupBy(row => row.ToolKey, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(row => row.RoleId).Where(roleId => roleId > 0).Distinct().OrderBy(id => id)
                    .ToArray(),
                StringComparer.Ordinal);

        var allRoleIds = rolesByTool.Values.SelectMany(ids => ids).Distinct().OrderBy(id => id).ToArray();
        IReadOnlyDictionary<long, string> roleNames = allRoleIds.Length == 0
            ? new Dictionary<long, string>()
            : await directory.GetRoleNamesAsync(allRoleIds, cancellationToken);
        HashSet<long> enabledRoleIds = allRoleIds.Length == 0
            ? []
            : (await directory.GetEnabledRoleIdsAsync(allRoleIds, cancellationToken)).ToHashSet();

        var items = tools.Select(tool =>
        {
            long[] roleIds = rolesByTool.TryGetValue(tool.ToolKey, out var ids) ? ids : [];
            var roleGrants = roleIds
                .Select(roleId => new AiToolRoleGrantItem(
                    roleId,
                    roleNames.TryGetValue(roleId, out var roleName) ? roleName : null,
                    ResolveGrantState(roleId, roleNames, enabledRoleIds)))
                .OrderBy(grant => GrantStateRank(grant.State))
                .ThenBy(grant => grant.RoleId)
                .ToList();
            var effectKind = string.Equals(tool.EffectKind, AiToolEffectKinds.Unspecified, StringComparison.Ordinal)
                ? null
                : tool.EffectKind;
            return new AiToolItem(
                tool.Name,
                tool.DisplayName,
                tool.Description,
                AiToolCategories.Resolve(tool.ToolKey),
                effectKind,
                tool.GroupKey,
                tool.GroupName,
                tool.ToolKey,
                tool.RequiresGrant,
                roleGrants);
        }).ToList();

        return new AiToolListResult(items);
    }

    private static string ResolveGrantState(long roleId, IReadOnlyDictionary<long, string> roleNames,
        HashSet<long> enabledRoleIds)
    {
        if (enabledRoleIds.Contains(roleId))
        {
            return "enabled";
        }

        return roleNames.ContainsKey(roleId) ? "disabled" : "missing";
    }

    private static int GrantStateRank(string state) => state switch
    {
        "enabled" => 0,
        "disabled" => 1,
        _ => 2
    };
}

/// <summary>可授权角色分页搜索（GET /ai/tool/roles）：仅返回存在且启用的角色</summary>
public sealed class GetAiToolRoleOptionsQueryHandler(ISystemDirectory directory)
    : IQueryHandler<GetAiToolRoleOptionsQuery, PageResult<AiToolRoleOption>>
{
    public async ValueTask<PageResult<AiToolRoleOption>> Handle(GetAiToolRoleOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var page = await directory.ListEnabledRolesAsync(query.Keyword, query.PageNum, query.PageSize,
            cancellationToken);
        var rows = page.Items
            .Select(item => new AiToolRoleOption(item.Id, item.Code, item.Name ?? string.Empty))
            .ToList();
        return PageResult.Build(rows, page.Total);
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
