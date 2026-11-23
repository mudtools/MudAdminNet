using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysNoticeQueryHandlers.cs。

/// <summary>
/// 分页查询公告列表（对应源 selectPageNoticeList）：
/// noticeTitle 模糊、noticeType/status/createBy 等值；默认 create_time 降序。
/// </summary>
public sealed record GetSysNoticePageQuery(
    PageQuery Page,
    string? NoticeTitle,
    string? NoticeType,
    string? Status,
    long? CreateBy,
    string? Keyword) : IQuery<PageResult<SysNoticeVo>>;

/// <summary>公告详情（对应源 GET /system/notice/{noticeId}）</summary>
public sealed record GetSysNoticeQuery(long NoticeId) : IQuery<SysNoticeVo?>;
