using System.IO.Compression;
using System.Text;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>技能 ZIP 字节读取：整包与单条目读取共用同一单文件上限，文本统一严格 UTF-8 解码。</summary>
internal static class AiSkillZipEntryReader
{
    internal static async Task<byte[]> ReadAllAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var quota = maxBytes > 0 ? maxBytes : int.MaxValue;
        await stream.CopyToAsync(buffer, quota + 1, ct);
        if (buffer.Length > quota)
        {
            throw new ServiceException("技能 ZIP 大小超过上限");
        }
        return buffer.ToArray();
    }

    internal static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, int maxBytes,
        CancellationToken ct)
    {
        using var output = new MemoryStream();
        await using var input = entry.Open();
        if (maxBytes > 0)
        {
            var buffer = new byte[81920];
            long total = 0;
            while (true)
            {
                var read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                if (read == 0)
                {
                    break;
                }
                total += read;
                if (total > maxBytes)
                {
                    throw new ServiceException($"技能文件「{entry.FullName}」超过单文件上限 {maxBytes / 1024}KB");
                }
                output.Write(buffer, 0, read);
            }
        }
        else
        {
            await input.CopyToAsync(output, ct);
        }
        return output.ToArray();
    }

    /// <summary>同步读取单条目（重建 ZIP 为同步流程），内部复用异步实现避免两套限额口径。</summary>
    internal static byte[] ReadEntry(ZipArchiveEntry entry, int maxBytes)
        => ReadEntryAsync(entry, maxBytes, CancellationToken.None).GetAwaiter().GetResult();

    internal static string DecodeUtf8(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new ServiceException("技能文件必须是 UTF-8 文本");
        }
    }
}
