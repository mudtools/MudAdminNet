using System.Text.Json;

using MudAdmin.Api.Contracts.AI;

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

    /// <summary>是否平台槽位（保存即生效、不进智能体提示词选择器；由 <see cref="AiPromptSlots"/> 判定）</summary>
    public bool IsSlot { get; set; }

    /// <summary>是否系统默认提示词（平台槽位或内置助手提示词；不支持删除，由 <see cref="AiSystemPrompts"/> 判定）</summary>
    public bool IsSystemPrompt { get; set; }

    /// <summary>草稿引用数（&gt;0 时删除被后端拦截）</summary>
    public int ReferenceDraft { get; set; }

    /// <summary>草稿锁定旧版本的数量（改版后这些草稿发布会被拦）</summary>
    public int ReferenceDraftStale { get; set; }

    /// <summary>已发布/归档快照引用数（正文已冻结，改删均不影响）</summary>
    public int ReferencePublished { get; set; }

    /// <summary>引用明细；仅详情端点回填，列表为空避免 N+1 与响应体膨胀</summary>
    public IReadOnlyList<SysAiPromptReferenceVo> References { get; set; } = [];
}

/// <summary>提示词引用明细（只暴露智能体标识与名称，不泄露其配置正文）。</summary>
public sealed class SysAiPromptReferenceVo
{
    public long AgentId { get; set; }
    public string AgentKey { get; set; } = string.Empty;
    public string AgentName { get; set; } = string.Empty;

    /// <summary>Draft / Published / Archived</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>草稿锁定的提示词版本；已发布/归档为冻结版本号</summary>
    public int? PinnedVersion { get; set; }
}

/// <summary>提示词版本历史视图（不含正文，正文单独存取，避免列表过重）。</summary>
public sealed class SysAiPromptVersionVo
{
    public int Version { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Remark { get; set; }
    public int ContentLength { get; set; }
    public long? CreateBy { get; set; }
    public DateTime? CreateTime { get; set; }

    /// <summary>该版本的正文快照（列表只回填当前选中/最新版；为 null 表示未展开）</summary>
    public string? Content { get; set; }
}

/// <summary>回滚入参：把历史版本的正文作为一次新编辑提交。</summary>
public sealed class SysAiPromptRollbackBo
{
    /// <summary>目标历史版本号</summary>
    public int? Version { get; set; }

    /// <summary>当前版本（乐观锁，缺失即拒绝）</summary>
    public int? ExpectedVersion { get; set; }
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

    /// <summary>
    /// 平台槽位过滤：true 仅槽位（平台内部指令），false 仅智能体提示词资产，null 不过滤。
    /// 管理端按资产类别分页展示，槽位清单仍以代码中的平台槽位注册表为唯一来源。
    /// </summary>
    public bool? IsSlot { get; set; }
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
    /// <summary>图标（Iconify 名称，如 lucide:bot）；资产级展示属性，留空表示未设置</summary>
    public string? Icon { get; set; }
    public string Status { get; set; } = string.Empty;
    /// <summary>适用端（逗号分隔：admin/biz/app）</summary>
    public string VisibleDomains { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    /// <summary>编排模式摘要（草稿优先、否则取已发布快照；缺省 config），供卡片标签展示</summary>
    public string OrchestrationMode { get; set; } = "config";
    /// <summary>编排图节点数摘要（非 graph 或未建图为 0），供卡片/概览展示</summary>
    public int? WorkflowNodeCount { get; set; }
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
    /// <summary>图标（Iconify 名称；空值 = 保持原值，空串 = 清除）</summary>
    public string? Icon { get; set; }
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
    /// <summary>图标（Iconify 名称；空值 = 保持原值，空串 = 清除）</summary>
    public string? Icon { get; set; }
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
    /// <summary>子智能体引用（关系表回填，升序）；快照 JSON 不保存 ID</summary>
    public IReadOnlyList<long> SubAgentIds { get; set; } = [];
    /// <summary>技能引用（关系表回填，升序）；快照 JSON 不保存 ID</summary>
    public IReadOnlyList<long> SkillVersionIds { get; set; } = [];
    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

/// <summary>草稿保存/回滚结果：DraftVersion/AssetVersion 为草稿行与资产行的乐观锁版本，调用方原样回写即可连续保存。</summary>
public sealed record SysAiAgentDraftResult(long AgentId, long AgentVersionId, int VersionNo)
{
    public int DraftVersion { get; init; } = 1;

    public int AssetVersion { get; init; } = 1;
}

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
