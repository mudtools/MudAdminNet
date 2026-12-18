using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 当前用户消息盒子：在最近 30 天窗口内按分类分页，并返回当前分类未读数。
/// 发送对象为全局 "0" 或 CSV 串包含当前用户，单页大小由持久化层限制在 100 条以内。
/// </summary>
public sealed record GetSysMessageBoxQuery(
    string Category,
    int PageNum = 1,
    int PageSize = 20) : IQuery<SysMessageBoxVo>;
