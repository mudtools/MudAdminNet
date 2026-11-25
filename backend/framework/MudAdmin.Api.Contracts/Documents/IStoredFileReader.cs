namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 存储对象内容（缺失时返回 null）；只读语义，不暴露厂商 SDK 类型。
/// <paramref name="OwnerId"/> 为上传者（sys_oss.create_by），供"按归属校验"的读取方使用。
/// </summary>
public sealed record StoredFileContent(byte[] Content, string? ContentType, string? FileName, long? OwnerId = null);

/// <summary>
/// 对象存储读取端口（按 sys_oss 主键读原文件）：
/// 打印模板等"按引用读文件"的模块无法直连存储适配器，统一经此端口取字节。
/// 实现见 <c>MudAdmin.Platform.Storage.StoredFileReader</c>（本地/S3 由 sys_oss_config 决定）。
/// </summary>
public interface IStoredFileReader
{
    /// <summary>按 OSS 主键读取文件内容；记录或对象不存在时返回 null</summary>
    Task<StoredFileContent?> ReadAsync(long ossId, CancellationToken ct = default);
}
