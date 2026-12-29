using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>AI 工具列表项（管理端；docs/需求说明-05-AI.md）</summary>
public sealed record AiToolItem(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("toolKey")] string ToolKey,
    [property: JsonPropertyName("requiresGrant")] bool RequiresGrant,
    [property: JsonPropertyName("roleIds")] IReadOnlyList<long> RoleIds);

/// <summary>角色选项（供工具授权页选择，避免前端再依赖角色查询权限）</summary>
public sealed record AiToolRoleOption(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("name")] string Name);

/// <summary>工具清单 + 可授权角色（GET /ai/tool/list）</summary>
public sealed record AiToolListResult(
    [property: JsonPropertyName("items")] IReadOnlyList<AiToolItem> Items,
    [property: JsonPropertyName("roles")] IReadOnlyList<AiToolRoleOption> Roles);

/// <summary>保存工具授权请求（PUT /ai/tool/grant；覆盖式：可见角色 = 给定集合）</summary>
public sealed record AiToolGrantRequest(
    [property: JsonPropertyName("toolKey")] string ToolKey,
    [property: JsonPropertyName("roleIds")] IReadOnlyList<long>? RoleIds);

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
