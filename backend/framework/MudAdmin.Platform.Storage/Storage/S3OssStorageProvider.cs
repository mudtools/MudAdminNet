using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Platform.Storage;

/// <summary>
/// S3 兼容对象存储实现（对应源 OssClient 的 S3 分支：MinIO/阿里云/腾讯云/七牛均走 S3 协议）。
/// 关键点（docs/需求说明-01-系统基础设施.md）：显式 ServiceURL + ForcePathStyle（MinIO 必需）、
/// 关闭默认 checksum 计算（S3 兼容端点不接受 aws-chunked 校验头），URL 优先自定义域名。
/// </summary>
public sealed class S3OssStorageProvider : IOssStorageProvider, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly string _prefix;
    private readonly string _scheme;
    private readonly string _endpoint;
    private readonly string? _domain;

    public S3OssStorageProvider(SysOssConfig config)
    {
        ServiceName = config.ConfigKey ?? "s3";
        _bucket = config.BucketName ?? string.Empty;
        _prefix = string.IsNullOrEmpty(config.Prefix) ? string.Empty : config.Prefix.Trim('/') + "/";
        _scheme = config.IsHttps == SystemConstants.Yes ? "https" : "http";
        _endpoint = config.Endpoint ?? string.Empty;
        _domain = string.IsNullOrWhiteSpace(config.Domain) ? null : config.Domain!.TrimEnd('/');

        var s3Config = new AmazonS3Config
        {
            ServiceURL = $"{_scheme}://{_endpoint}",
            ForcePathStyle = true,
            AuthenticationRegion = string.IsNullOrWhiteSpace(config.Region) ? "us-east-1" : config.Region,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED
        };

        _client = new AmazonS3Client(new BasicAWSCredentials(config.AccessKey ?? string.Empty,
            config.SecretKey ?? string.Empty), s3Config);
    }

    public string ServiceName { get; }

    public async Task<OssPutResult> PutAsync(Stream content, string key, string? contentType,
        CancellationToken ct = default)
    {
        var objectKey = _prefix + key;
        var request = new PutObjectRequest
        {
            BucketName = _bucket,
            Key = objectKey,
            InputStream = content,
            AutoCloseStream = false,
            // AWSSDK v4 仅在 HTTPS 下允许关闭载荷签名（内网 MinIO 常用 HTTP，关闭会直接被 SDK 拒绝）；
            // HTTPS 关闭可避免 aws-chunked 校验头被 S3 兼容端点拒收，HTTP 则回退为真实载荷签名。
            DisablePayloadSigning = _scheme == "https"
        };
        if (!string.IsNullOrEmpty(contentType))
        {
            request.ContentType = contentType;
        }

        var response = await _client.PutObjectAsync(request, ct);
        return new OssPutResult(key, GetUrl(key), content.Length);
    }

    public async Task<OssGetResult> GetAsync(string key, CancellationToken ct = default)
    {
        try
        {
            using var response = await _client.GetObjectAsync(_bucket, _prefix + key, ct);
            using var buffer = new MemoryStream();
            await response.ResponseStream.CopyToAsync(buffer, ct);
            return new OssGetResult(buffer.ToArray(), response.Headers.ContentType);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return new OssGetResult(null, null);
        }
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
        => await _client.DeleteObjectAsync(_bucket, _prefix + key, ct);

    public async Task<bool> ExistsAsync(string key, CancellationToken ct = default)
    {
        try
        {
            await _client.GetObjectMetadataAsync(_bucket, _prefix + key, ct);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    /// <summary>URL：优先自定义域名，否则 {scheme}://{endpoint}/{bucket}/{key}（path-style）</summary>
    public string GetUrl(string key)
    {
        var objectKey = _prefix + key;
        return _domain is not null
            ? $"{_domain}/{objectKey}"
            : $"{_scheme}://{_endpoint}/{_bucket}/{objectKey}";
    }

    /// <summary>
    /// 预签名下载地址（源 OssClient.getPrivateUrl）：私有桶回显带签名的临时直链。
    /// 即使配置了自定义域名也走预签名——域名直链对私有桶会 403。
    /// </summary>
    public async Task<string> GetPresignedUrlAsync(string key, TimeSpan expiry, CancellationToken ct = default)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _bucket,
            Key = _prefix + key,
            Verb = HttpVerb.GET,
            // 预签名默认走 HTTPS，与 ServiceURL 的 scheme 无关；HTTP 内网端点必须显式声明，
            // 否则签名地址指向 9000 的明文端口会造成 TLS 握手失败。
            Protocol = _scheme == "https" ? Protocol.HTTPS : Protocol.HTTP,
            Expires = DateTime.UtcNow.Add(expiry <= TimeSpan.Zero ? TimeSpan.FromHours(1) : expiry),
        };
        return await _client.GetPreSignedURLAsync(request);
    }

    public void Dispose() => _client.Dispose();
}
