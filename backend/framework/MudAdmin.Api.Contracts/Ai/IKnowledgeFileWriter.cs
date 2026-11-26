namespace MudAdmin.Api.Contracts.Ai;

/// <summary>知识文件写入结果；字节已流入既有 OSS，知识表只保存引用</summary>
public sealed record AiStoredFileRef(long OssId, string FileName, string? ContentType, long Size);

/// <summary>知识模块文件写入端口；实现复用系统 OSS 唯一上传管道</summary>
public interface IKnowledgeFileWriter
{
    Task<AiStoredFileRef> WriteAsync(string originalName, string? contentType, long length, Stream content,
        CancellationToken ct = default);
}
