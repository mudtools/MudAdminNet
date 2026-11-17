using RuoYi.Api.Contracts.Dtos.Monitor;

namespace RuoYi.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/CacheMonitorQueryHandler.cs。

/// <summary>
/// Redis 缓存监控信息（对应源 GET /monitor/cache）：
/// 服务端 INFO（扁平化）+ 当前库键数 + 命令调用统计。
/// </summary>
public sealed record GetCacheMonitorQuery : IQuery<CacheListInfoVo>;
