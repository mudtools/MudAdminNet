namespace MudAdmin.Application.System.Ports;

/// <summary>存储写入结果（对象 key + 可访问 URL + 字节数）</summary>
public sealed record OssPutResult(string Key, string Url, long Size);

/// <summary>存储读取结果（内容 + 内容类型，缺失时 Content 为 null）</summary>
public sealed record OssGetResult(byte[]? Content, string? ContentType);

/// <summary>
/// 对象存储端口（对应源 OssClient 的最小能力集合：上传/读取/删除/存在性/URL）。
/// 实现位于 Infrastructure.Storage：本地磁盘（默认）与 S3 兼容（AWSSDK.S3，后续按 sys_oss_config 多配置装配）。
/// 应用层只处理 key 与 URL，不感知厂商 SDK。
/// </summary>
public interface IOssStorageProvider
{
    /// <summary>服务商标识（落库 sys_oss.service，如 local）</summary>
    string ServiceName { get; }

    /// <summary>上传（key 由调用方按日期/文件名生成）</summary>
    Task<OssPutResult> PutAsync(Stream content, string key, string? contentType, CancellationToken ct = default);

    /// <summary>读取对象内容</summary>
    Task<OssGetResult> GetAsync(string key, CancellationToken ct = default);

    /// <summary>删除对象（不存在时静默）</summary>
    Task DeleteAsync(string key, CancellationToken ct = default);

    /// <summary>对象是否存在</summary>
    Task<bool> ExistsAsync(string key, CancellationToken ct = default);

    /// <summary>生成对象访问地址（public 直链）</summary>
    string GetUrl(string key);

    /// <summary>
    /// 生成预签名下载地址（对应源 OssClient.getPrivateUrl，私有桶直链回显）：
    /// S3 走 GetPreSignedURL（GET + 过期时间），本地存储无签名语义，直接返回直链。
    /// </summary>
    Task<string> GetPresignedUrlAsync(string key, TimeSpan expiry, CancellationToken ct = default);
}
