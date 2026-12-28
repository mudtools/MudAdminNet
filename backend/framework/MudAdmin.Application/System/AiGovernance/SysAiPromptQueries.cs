using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;

/// <summary>提示词分页（标识/名称模糊及跨列关键字）。</summary>
public sealed record GetSysAiPromptPageQuery(PageQuery Page, SysAiPromptQueryBo Query, string? Keyword)
    : IQuery<PageResult<SysAiPromptVo>>;

public sealed record GetSysAiPromptQuery(long Id) : IQuery<SysAiPromptVo?>;

/// <summary>提示词版本历史（元数据 + 最新版正文；<paramref name="IncludeVersion"/> 指定时额外回填该版正文）。</summary>
public sealed record GetSysAiPromptVersionsQuery(long PromptId, int? IncludeVersion = null)
    : IQuery<IReadOnlyList<SysAiPromptVersionVo>>;
