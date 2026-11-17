using System.IO.Compression;
using System.Text;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.Tool;

/// <summary>下载结果（zip 字节流 + 建议文件名，表示层直接写响应）</summary>
public sealed record GenDownloadResult(byte[] Content, string FileName);

/// <summary>
/// 生成结果打包（对应源 GenController.download 的 zip 输出）：
/// 以「产物路径」为 zip 内条目名，UTF-8 无 BOM 写入，保持目录层级（Domain/、Api/…）。
/// </summary>
public sealed record GetGenDownloadQuery(string TableName) : IQuery<GenDownloadResult>;

/// <summary>zip 打包（纯函数，便于单测）</summary>
public static class GenZipPacker
{
    /// <summary>将「路径 → 内容」字典打包为 zip 字节数组</summary>
    public static byte[] Pack(IReadOnlyDictionary<string, string> files)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in files)
            {
                var entry = archive.CreateEntry(path.Replace('\\', '/'), CompressionLevel.Optimal);
                using var stream = entry.Open();
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.Write(content);
            }
        }
        return buffer.ToArray();
    }
}
