using System.Collections.Concurrent;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Platform.Storage;

/// <summary>
/// 存储提供程序解析（对应源 OssFactory.instance(configKey)）：
/// - 未指定 service → 取 sys_oss_config 中 status=Y 的默认配置；
/// - 指定 service → 按 config_key 取配置；
/// - 无配置或配置为 local → 回退本地磁盘实现（零配置可用的开发默认）。
/// S3 客户端按「配置指纹」缓存（进程级），配置变更后指纹变化即重建，避免请求间重建连接。
/// </summary>
public sealed class OssProviderResolver(ISysOssConfigRepository configRepository, LocalOssStorageProvider local)
    : IOssProviderResolver
{
    private static readonly ConcurrentDictionary<string, S3OssStorageProvider> ProviderCache = new(StringComparer.Ordinal);

    public Task<IOssStorageProvider> ResolveAsync(string? service, CancellationToken ct = default)
        => ResolveCoreAsync(service, ct, false);

    public Task<IOssStorageProvider> ResolvePrivateAsync(string? service, CancellationToken ct = default)
        => ResolveCoreAsync(service, ct, true);

    private async Task<IOssStorageProvider> ResolveCoreAsync(string? service, CancellationToken ct,
        bool requirePrivate)
    {
        var config = string.IsNullOrWhiteSpace(service)
            ? await configRepository.GetDefaultAsync(ct)
            : await configRepository.GetByKeyAsync(service, ct);

        if (config is null || string.IsNullOrEmpty(config.ConfigKey) || config.ConfigKey == "local")
        {
            return local;
        }

        if (requirePrivate && config.AccessPolicy != "0")
        {
            throw new ServiceException("文档中心专用 S3 配置必须使用私有桶");
        }

        var fingerprint = Fingerprint(config);
        if (ProviderCache.TryGetValue(fingerprint, out var cached))
        {
            return cached;
        }

        var provider = new S3OssStorageProvider(config);
        ProviderCache[fingerprint] = provider;
        return provider;
    }

    /// <summary>配置指纹（连接参数变化即视为新配置，避免复用过期客户端；含密钥以便轮换后立即生效）</summary>
    private static string Fingerprint(SysOssConfig config)
        => string.Join('|', config.ConfigKey, config.Endpoint, config.BucketName, config.AccessKey, config.SecretKey,
            config.IsHttps, config.Region, config.Prefix, config.Domain);
}
