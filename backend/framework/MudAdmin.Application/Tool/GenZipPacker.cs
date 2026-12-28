using System.IO.Compression;
using System.Text;

namespace MudAdmin.Application.Tool;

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
