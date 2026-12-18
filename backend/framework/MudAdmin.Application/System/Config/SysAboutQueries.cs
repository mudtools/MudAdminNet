using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.System;

// 读侧说明：Query 定义在应用层，实现位于 Persistence.FreeSql/ReadModels/System/AboutInfoQueryHandler.cs。

/// <summary>
/// 后端服务信息（GET /system/about；登录即可查看，只暴露版本与运行时，不含敏感配置）。
/// 运行环境由宿主（Api）传入，读模型不反向依赖 <c>IHostEnvironment</c>，避免非 Web 宿主/测试容器无法构造。
/// </summary>
public sealed record GetAboutInfoQuery(string EnvironmentName) : IQuery<AboutInfoVo>;
