using System.Globalization;
using MudAdmin.Application.System;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.Application.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 技能元数据依赖校验：声明的工具键必须在工具目录中、权限码必须在启用菜单中、
/// MCP 服务必须已启用。三个端口均为可选，未装配时退化为仅结构校验，不阻断主流程。
/// 校验在上传 / 在线编辑（含 MCP）与回滚（跳过 MCP，历史快照等价复制）三处统一执行。
/// </summary>
public sealed class AiSkillDependencyValidator(
    IEnumerable<IAiToolCatalog> toolCatalogs,
    IEnumerable<ISysMenuRepository> menuRepositories,
    IEnumerable<IAiMcpServerDirectory> mcpServerDirectories)
{
    private readonly IAiToolCatalog? _toolCatalog =
        AiCapabilityResolver.SingleOrNone(toolCatalogs, "工具目录");

    private readonly ISysMenuRepository? _menuRepository =
        AiCapabilityResolver.SingleOrNone(menuRepositories, "菜单仓储");

    private readonly IAiMcpServerDirectory? _mcpServerDirectory =
        AiCapabilityResolver.SingleOrNone(mcpServerDirectories, "MCP 服务目录");

    /// <param name="includeMcpCheck">回滚复制历史元数据时传 false（MCP 提示仅在上传/编辑校验）。</param>
    public async Task ValidateAsync(
        AiSkillMetadata metadata,
        bool includeMcpCheck = true,
        CancellationToken ct = default)
    {
        if (metadata.IsEmpty)
        {
            return;
        }
        try
        {
            metadata.EnsureValid();
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }

        var (missingTools, missingPermissions, unavailableMcp) =
            await CollectMissingAsync(metadata, includeMcpCheck, ct);
        if (missingTools.Length > 0)
        {
            throw new ServiceException($"技能声明的工具不存在：{string.Join("、", missingTools)}");
        }
        if (missingPermissions.Length > 0)
        {
            throw new ServiceException($"技能声明的权限不存在：{string.Join("、", missingPermissions)}");
        }
        if (unavailableMcp.Length > 0)
        {
            throw new ServiceException($"技能依赖的 MCP 服务不存在或未启用：{string.Join("、", unavailableMcp)}");
        }
    }

    /// <summary>
    /// 依赖诊断：与发布校验共用同一套存在性口径，但只收集不拒绝。
    /// 用于版本详情提示「声明合法但当前不可用」的运行期风险；空元数据直接返回全空诊断。
    /// </summary>
    public async Task<AiSkillDependencyDiagnosticsDto> DiagnoseAsync(AiSkillMetadata metadata,
        CancellationToken ct = default)
    {
        if (metadata.IsEmpty)
        {
            return new AiSkillDependencyDiagnosticsDto([], [], []);
        }
        var (missingTools, missingPermissions, unavailableMcp) =
            await CollectMissingAsync(metadata, includeMcpCheck: true, ct);
        return new AiSkillDependencyDiagnosticsDto(missingTools, missingPermissions, unavailableMcp);
    }

    private async Task<(string[] MissingTools, string[] MissingPermissions, string[] UnavailableMcp)> CollectMissingAsync(
        AiSkillMetadata metadata, bool includeMcpCheck, CancellationToken ct)
    {
        string[] missingTools = [];
        if (_toolCatalog is not null && metadata.BoundTools.Count > 0)
        {
            var registered = (await _toolCatalog.ListAsync(ct))
                .Select(descriptor => descriptor.ToolKey)
                .ToHashSet(StringComparer.Ordinal);
            missingTools = metadata.BoundTools
                .Where(toolKey => !registered.Contains(toolKey))
                .ToArray();
        }

        string[] missingPermissions = [];
        if (_menuRepository is not null && metadata.RequiredPermissions.Count > 0)
        {
            var permissions = await _menuRepository.ListPermissionsAsync(ct);
            missingPermissions = metadata.RequiredPermissions
                .Where(permission => !permissions.Contains(permission))
                .ToArray();
        }

        string[] unavailableMcp = [];
        if (includeMcpCheck && _mcpServerDirectory is not null && metadata.McpServerIds.Count > 0)
        {
            var enabled = (await _mcpServerDirectory.ListEnabledAsync(ct))
                .Select(server => server.Id)
                .ToHashSet();
            unavailableMcp = metadata.McpServerIds
                .Where(id => !long.TryParse(id.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                             || !enabled.Contains(value))
                .ToArray();
        }

        return (missingTools, missingPermissions, unavailableMcp);
    }
}
