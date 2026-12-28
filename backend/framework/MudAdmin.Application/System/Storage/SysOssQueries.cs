using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;

/// <summary>获取文件预签名地址（私有桶回显；新增端点，不改变源端既有契约）</summary>
public sealed record GetSysOssPresignedUrlQuery(long OssId, int ExpireSeconds) : IQuery<string>;

/// <summary>
/// 文件分页
/// fileName 模糊、originalName 模糊、service 等值、创建时间区间；默认 oss_id 降序。
/// </summary>
public sealed record GetSysOssPageQuery(PageQuery Page, string? FileName, string? OriginalName, string? Service,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<PageResult<SysOssVo>>;

/// <summary>按 ID 批量查询</summary>
public sealed record GetSysOssByIdsQuery(long[] OssIds) : IQuery<IReadOnlyList<SysOssVo>>;

/// <summary>下载文件</summary>
public sealed record DownloadSysOssQuery(long OssId) : IQuery<SysOssDownloadVo>;
