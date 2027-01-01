using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>AI 工具列表项（管理端；docs/需求说明-05-AI.md）</summary>
public sealed record AiToolItem(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("categoryCode")] string CategoryCode,
    [property: JsonPropertyName("effectKind")] string? EffectKind,
    [property: JsonPropertyName("groupKey")] string? GroupKey,
    [property: JsonPropertyName("groupName")] string? GroupName,
    [property: JsonPropertyName("toolKey")] string ToolKey,
    [property: JsonPropertyName("requiresGrant")] bool RequiresGrant,
    [property: JsonPropertyName("roleGrants")] IReadOnlyList<AiToolRoleGrantItem> RoleGrants);

/// <summary>工具已授权角色明细：区分启用、停用与已删除的历史孤儿授权</summary>
public sealed record AiToolRoleGrantItem(
    [property: JsonPropertyName("roleId")] long RoleId,
    [property: JsonPropertyName("roleName")] string? RoleName,
    [property: JsonPropertyName("state")] string State);

/// <summary>角色选项（供工具授权页搜索分页选择，避免前端再依赖角色查询权限）</summary>
public sealed record AiToolRoleOption(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("code")] string? Code,
    [property: JsonPropertyName("name")] string Name);

/// <summary>工具清单结果（GET /ai/tool/list）</summary>
public sealed record AiToolListResult(
    [property: JsonPropertyName("items")] IReadOnlyList<AiToolItem> Items);

/// <summary>保存工具授权请求（PUT /ai/tool/grant；覆盖式：可见角色 = 给定集合）</summary>
public sealed record AiToolGrantRequest(
    [property: JsonPropertyName("toolKey")] string ToolKey,
    [property: JsonPropertyName("roleIds")] IReadOnlyList<long>? RoleIds);

/// <summary>批量授权单工具差集（增量语义：只加/减指定角色，不影响其余角色）</summary>
public sealed record AiToolGrantDeltaItem(
    [property: JsonPropertyName("toolKey")] string ToolKey,
    [property: JsonPropertyName("addRoleIds")] IReadOnlyList<long>? AddRoleIds,
    [property: JsonPropertyName("removeRoleIds")] IReadOnlyList<long>? RemoveRoleIds);

/// <summary>批量差集授权请求（PUT /ai/tool/grants）</summary>
public sealed record AiToolGrantDeltaRequest(
    [property: JsonPropertyName("items")] IReadOnlyList<AiToolGrantDeltaItem> Items);

/// <summary>批量差集授权结果</summary>
public sealed record AiToolGrantDeltaResult(
    [property: JsonPropertyName("changedToolCount")] int ChangedToolCount,
    [property: JsonPropertyName("addedCount")] int AddedCount,
    [property: JsonPropertyName("removedCount")] int RemovedCount);

/// <summary>编排可选普通工具项（GET /ai/tool/options；仅含普通工具描述符字段）</summary>
public sealed record AiToolOptionItem(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("requiresGrant")] bool RequiresGrant,
    [property: JsonPropertyName("writesData")] bool WritesData);

/// <summary>编排可选普通工具候选列表（GET /ai/tool/options）</summary>
public sealed record AiToolOptionListResult(
    [property: JsonPropertyName("items")] IReadOnlyList<AiToolOptionItem> Items);
