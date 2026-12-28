using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;

/// <summary>配置分页</summary>
public sealed record GetSysOssConfigPageQuery(PageQuery Page, string? ConfigKey, string? BucketName, string? Status,
    string? Keyword)
    : IQuery<PageResult<SysOssConfigVo>>;

/// <summary>配置详情</summary>
public sealed record GetSysOssConfigQuery(long OssConfigId) : IQuery<SysOssConfigVo?>;
