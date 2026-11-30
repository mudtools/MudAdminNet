namespace MudAdmin.Api.Contracts.Documents;

/// <summary>文档中心托管的文件元数据；读取时 <see cref="Content"/> 由调用方负责释放。</summary>
public sealed record DocumentStoredFile(
    long OssId,
    string FileName,
    string ContentType,
    long Size,
    Stream? Content = null);

/// <summary>文档中心文件端口：写入复用系统 OSS，读取不暴露厂商 SDK，删除必须幂等。</summary>
public interface IDocumentFileStore
{
    Task<DocumentStoredFile> WriteAsync(
        string originalName,
        string contentType,
        long length,
        Stream content,
        CancellationToken ct = default);

    Task<DocumentStoredFile?> ReadAsync(long ossId, CancellationToken ct = default);

    Task DeleteAsync(long ossId, CancellationToken ct = default);
}
