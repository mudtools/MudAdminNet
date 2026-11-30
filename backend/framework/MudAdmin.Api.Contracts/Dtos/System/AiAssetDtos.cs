using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>提示词视图（正文是独立资产，不被模型级指令覆盖）。</summary>
public sealed class SysAiPromptVo
{
    public long Id { get; set; }
    public string PromptKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string? Remark { get; set; }
    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

/// <summary>提示词新增/修改入参；PromptKey 创建后不可修改。</summary>
public sealed class SysAiPromptBo
{
    public long? Id { get; set; }
    public string? PromptKey { get; set; }
    public string? Name { get; set; }
    public string? Content { get; set; }
    public string? Remark { get; set; }
    public int? Version { get; set; }
}

public sealed class SysAiPromptQueryBo
{
    public string? PromptKey { get; set; }
    public string? Name { get; set; }
}

/// <summary>
/// 智能体列表与基础信息视图；草稿与已发布版本 ID 供管理端定位当前配置。
/// 禁止加入 Config/ConfigJson 或任何 Header、Token、Secret 凭据，列表调用方只需选择标识与名称。
/// </summary>
public sealed class SysAiAgentVo
{
    public long Id { get; set; }
    public string AgentKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Status { get; set; } = string.Empty;
    /// <summary>适用端（逗号分隔：admin/biz/app）</summary>
    public string VisibleDomains { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public long? DraftVersionId { get; set; }
    public long? PublishedVersionId { get; set; }
    public int? PublishedVersionNo { get; set; }
    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

/// <summary>智能体新增/修改入参；AgentKey 创建后不可修改。</summary>
public sealed class SysAiAgentBo
{
    public long? Id { get; set; }
    public string? AgentKey { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? Status { get; set; }
    /// <summary>适用端（逗号分隔：admin/biz/app；空值 = 保持原值/admin）</summary>
    public string? VisibleDomains { get; set; }
    public int? Version { get; set; }
}

public sealed class SysAiAgentQueryBo
{
    public string? AgentKey { get; set; }
    public string? Name { get; set; }
    public string? Status { get; set; }
    public bool? IsBuiltIn { get; set; }
}

/// <summary>保存草稿入参；Config 与 ConfigJson 二选一。</summary>
public sealed class SysAiAgentDraftBo
{
    public long? AgentId { get; set; }
    public string? AgentKey { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? Status { get; set; }
    /// <summary>适用端（逗号分隔：admin/biz/app；空值 = 保持原值/admin）</summary>
    public string? VisibleDomains { get; set; }
    public int? Version { get; set; }
    public long? AgentVersionId { get; set; }
    public int? DraftVersion { get; set; }
    public AiAgentDraftConfig? Config { get; set; }
    public string? ConfigJson { get; set; }
    public IReadOnlyList<long>? KnowledgeIds { get; set; }
}

/// <summary>版本视图；已发布/归档版本的 ConfigJson 即当时快照。</summary>
public sealed class SysAiAgentVersionVo
{
    public long Id { get; set; }
    public long AgentId { get; set; }
    public int VersionNo { get; set; }
    public string Status { get; set; } = string.Empty;
    public string ConfigJson { get; set; } = string.Empty;
    public string ConfigHash { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public IReadOnlyList<long> KnowledgeIds { get; set; } = [];
    public IReadOnlyList<string> McpServerIds { get; set; } = [];
    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

public sealed record SysAiAgentDraftResult(long AgentId, long AgentVersionId, int VersionNo);

public sealed class SysAiAssetDeleteBo
{
    public int[] Versions { get; set; } = [];
}

public sealed class SysAiAgentPublishBo
{
    public long AgentVersionId { get; set; }
    public int Version { get; set; }
}

public sealed class SysAiAgentRollbackBo
{
    public long SourceVersionId { get; set; }
    public int AgentVersion { get; set; }
}

public sealed class SysAiAgentArchiveBo
{
    public long AgentVersionId { get; set; }
    public int Version { get; set; }
}

public sealed class SysAiAgentDiscardDraftBo
{
    public long AgentVersionId { get; set; }
    public int Version { get; set; }
}

public sealed record SysAiAgentConfigDiff(
    string Path,
    string Type,
    JsonElement? Before,
    JsonElement? After);

public sealed record SysAiAgentVersionCompareResult(
    long BaseVersionId,
    int BaseVersionNo,
    string BaseConfigHash,
    long TargetVersionId,
    int TargetVersionNo,
    string TargetConfigHash,
    IReadOnlyList<SysAiAgentConfigDiff> Differences);
