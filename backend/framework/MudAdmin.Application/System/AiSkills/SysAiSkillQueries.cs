using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;

/// <summary>技能列表（管理端，真分页）：行 = 技能资产 + 最新版本摘要。</summary>
public sealed record GetAiSkillListQuery(PageQuery Page, string? Name, string? Status,
    DateTime? BeginTime, DateTime? EndTime) : IQuery<PageResult<AiSkillVo>>;

/// <summary>技能详情（资产 + 最新版本摘要 + 真实版本数与活动引用数）。</summary>
public sealed record GetAiSkillQuery(long SkillId) : IQuery<AiSkillVo?>;

/// <summary>版本历史（技能下全部未删除版本，版本降序）。</summary>
public sealed record GetAiSkillVersionsQuery(long SkillId) : IQuery<IReadOnlyList<AiSkillVersionVo>>;

/// <summary>版本详情（含正文与资源明细）。</summary>
public sealed record GetAiSkillVersionDetailQuery(long VersionId) : IQuery<AiSkillVersionDetailVo>;

/// <summary>引用影响面（技能全部版本的全部引用，含归档）。</summary>
public sealed record GetAiSkillReferencesQuery(long SkillId) : IQuery<IReadOnlyList<AiSkillReferenceVo>>;

/// <summary>版本 ZIP 下载地址（presigned URL）。</summary>
public sealed record GetAiSkillDownloadUrlQuery(long VersionId, int? ExpireSeconds) : IQuery<string>;

/// <summary>单个文本资源内容预览。</summary>
public sealed record GetAiSkillResourceContentQuery(long VersionId, string Path) : IQuery<AiSkillResourceContentVo>;

/// <summary>按版本 ID 批量解析已绑定技能/最新版本/启停/删除状态。</summary>
public sealed record GetAiSkillBindInfoQuery(long[] VersionIds) : IQuery<IReadOnlyList<AiSkillBindInfoVo>>;

/// <summary>技能效果指标（半开区间 [begin, end)；两端可空表示不限）。</summary>
public sealed record GetAiSkillMetricsQuery(long SkillId, DateTime? BeginTime, DateTime? EndTime)
    : IQuery<AiSkillMetricsVo>;
