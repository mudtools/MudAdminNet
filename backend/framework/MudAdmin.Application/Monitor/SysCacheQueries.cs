using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/CacheMonitorQueryHandler.cs。

/// <summary>
/// Redis 缓存监控信息
/// 服务端 INFO（扁平化）+ 当前库键数 + 命令调用统计。
/// </summary>
public sealed record GetCacheMonitorQuery : IQuery<CacheListInfoVo>;

/// <summary>缓存名称清单</summary>
public sealed record GetCacheNamesQuery : IQuery<IReadOnlyList<CacheNameVo>>;

/// <summary>某缓存下的键列表</summary>
public sealed record GetCacheKeysQuery(string CacheName) : IQuery<IReadOnlyList<string>>;

/// <summary>缓存键值详情</summary>
public sealed record GetCacheValueQuery(string CacheName, string CacheKey) : IQuery<CacheInfoVo>;
