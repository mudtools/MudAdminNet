using MudAdmin.Api.Contracts.Dtos.Monitor;

namespace MudAdmin.Application.Monitor;

// 读侧说明：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/ServerInfoQueryHandler.cs。

/// <summary>服务节点运行信息（GET /monitor/server/info；只读观测，复用就绪探针）</summary>
public sealed record GetServerInfoQuery : IQuery<ServerInfoVo>;
