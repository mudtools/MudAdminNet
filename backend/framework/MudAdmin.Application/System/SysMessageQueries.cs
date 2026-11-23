using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 当前用户消息盒子（对应源 GET /resource/message/box）：
/// 按 system/notice/workflow 三组返回最近 30 天、每组最多 100 条（发送对象为全局 "0" 或含当前用户）。
/// </summary>
public sealed record GetSysMessageBoxQuery : IQuery<SysMessageBoxVo>;
