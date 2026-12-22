namespace MudAdmin.Api.Contracts.Ai;

/// <summary>知识文件写入结果；字节已流入既有 OSS，知识表只保存引用</summary>
public sealed record AiStoredFileRef(long OssId, string FileName, string? ContentType, long Size);

/// <summary>知识模块文件写入端口；实现复用系统 OSS 唯一上传管道</summary>
public interface IKnowledgeFileWriter
{
    /// <param name="objectKeyPrefix">对象键前缀（如附件目录）；为空走通用 yyyy/MM/dd 命名</param>
    Task<AiStoredFileRef> WriteAsync(string originalName, string? contentType, long length, Stream content,
         string? objectKeyPrefix = null, CancellationToken ct = default);
}

/// <summary>
/// 知识模块文件删除端口：直传文档删除后清理其独占的 OSS 记录与对象（FR-8.5 删除幂等）。
/// 与文档中心 <c>IDocumentFileStore</c> 不同：知识文件不是文档中心私有文件，
/// 不做 <c>private/document-library/</c> 前缀校验，也不要求私有桶解析。
/// </summary>
public interface IKnowledgeFileStore
{
    Task DeleteAsync(long ossId, CancellationToken ct = default);
}
