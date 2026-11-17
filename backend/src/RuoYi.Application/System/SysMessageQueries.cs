using RuoYi.Api.Contracts.Dtos.System;

namespace RuoYi.Application.System;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/System/SysMessageQueryHandlers.cs。

/// <summary>
/// 当前用户消息盒子（对应源 GET /resource/message/box）：
/// 按 system/notice/workflow 三组返回最近 30 天、每组最多 100 条（发送对象为全局 "0" 或含当前用户）。
/// </summary>
public sealed record GetSysMessageBoxQuery : IQuery<SysMessageBoxVo>;
