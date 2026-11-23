using Microsoft.Extensions.Options;

using RuoYi.Application.System.Ports;

namespace RuoYi.Infrastructure.Storage;

/// <summary>
/// 本地磁盘存储实现（默认 provider）：key 直接映射为 {RootPath}/{key}，
/// URL 为 {PublicBase}/{key}；内容类型按后缀推断，供下载响应使用。
/// </summary>
public sealed class LocalOssStorageProvider(IOptions<OssOptions> options) : IOssStorageProvider
{
    private readonly OssOptions _options = options.Value;

    public string ServiceName => "local";

    public async Task<OssPutResult> PutAsync(Stream content, string key, string? contentType,
        CancellationToken ct = default)
    {
        var path = ResolvePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using (var target = File.Create(path))
        {
            await content.CopyToAsync(target, ct);
        }

        var size = new FileInfo(path).Length;
        return new OssPutResult(key, GetUrl(key), size);
    }

    public async Task<OssGetResult> GetAsync(string key, CancellationToken ct = default)
    {
        var path = ResolvePath(key);
        if (!File.Exists(path))
        {
            return new OssGetResult(null, null);
        }

        var content = await File.ReadAllBytesAsync(path, ct);
        return new OssGetResult(content, null);
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = ResolvePath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
        => Task.FromResult(File.Exists(ResolvePath(key)));

    public string GetUrl(string key)
    {
        var baseUrl = _options.PublicBase.TrimEnd('/');
        return $"{baseUrl}/{key.Replace('\\', '/')}";
    }

    /// <summary>本地存储无签名语义：直链即最终地址（过期时间忽略）</summary>
    public Task<string> GetPresignedUrlAsync(string key, TimeSpan expiry, CancellationToken ct = default)
        => Task.FromResult(GetUrl(key));

    /// <summary>key → 物理路径（拒绝越权路径穿越）</summary>
    private string ResolvePath(string key)
    {
        var root = _options.RootPath;
        var safeKey = key.Replace('\\', '/').TrimStart('/');
        if (safeKey.Contains("..", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("非法的对象 key");
        }

        return Path.Combine(root, safeKey);
    }
}
