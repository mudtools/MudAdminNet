using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/System/SysSocialQueryHandlers.cs。

/// <summary>
/// 当前登录用户的社会化账号绑定列表（对应源 GET /system/social/list）。
/// 源端无权限注解：仅返回登录用户自身的绑定关系。
/// </summary>
public sealed record GetSysSocialListQuery : IQuery<IReadOnlyList<SysSocialVo>>;
