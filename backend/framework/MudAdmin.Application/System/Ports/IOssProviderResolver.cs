using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 存储提供程序解析端口（对应源 OssFactory.instance(configKey)）：
/// 上传取默认配置（sys_oss_config.status=Y），下载/删除按记录上的 service 精确取；
/// 无匹配配置时回退本地磁盘实现，保证零配置可用。
/// </summary>
public interface IOssProviderResolver
{
    /// <summary>按配置 key 解析；<paramref name="service"/> 为空表示取默认配置</summary>
    Task<IOssStorageProvider> ResolveAsync(string? service, CancellationToken ct = default);

    /// <summary>解析私有存储；S3 配置的桶必须为 private，否则拒绝。</summary>
    Task<IOssStorageProvider> ResolvePrivateAsync(string? service, CancellationToken ct = default);
}

/// <summary>对象存储配置仓储端口（对应源 SysOssConfigMapper；sys_oss_config 逻辑删除）</summary>
public interface ISysOssConfigRepository
{
    /// <summary>按主键加载</summary>
    Task<SysOssConfig?> GetAsync(long ossConfigId, CancellationToken ct = default);

    /// <summary>按配置 key 加载（解析存储提供程序）</summary>
    Task<SysOssConfig?> GetByKeyAsync(string configKey, CancellationToken ct = default);

    /// <summary>取默认配置（status = Y）</summary>
    Task<SysOssConfig?> GetDefaultAsync(CancellationToken ct = default);

    /// <summary>配置 key 唯一性校验（排除 excludeId）</summary>
    Task<bool> ExistsByKeyAsync(string configKey, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增配置</summary>
    Task AddAsync(SysOssConfig entity, CancellationToken ct = default);

    /// <summary>修改配置（0 行受影响表示目标不存在）</summary>
    Task<bool> UpdateAsync(SysOssConfig entity, CancellationToken ct = default);

    /// <summary>把所有配置状态置为指定值（默认切换前置 N）</summary>
    Task<int> SetAllStatusAsync(string status, CancellationToken ct = default);

    /// <summary>批量逻辑删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ossConfigIds, CancellationToken ct = default);
}
