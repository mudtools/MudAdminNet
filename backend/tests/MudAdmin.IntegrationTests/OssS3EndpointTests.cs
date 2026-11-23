using System.Net;
using System.Text;

using MudAdmin.Domain.System;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.IntegrationTests;

/// <summary>
/// S3 兼容对象存储**实端点**验证（M0 WP0.6 / AWSSDK.S3 对 MinIO 的真实连通性）：
/// 上传 → 存在性 → 读回 → 预签名直链下载 → 删除，覆盖 checksum 关闭、path-style、私有桶签名三处易踩坑。
///
/// 该用例默认跳过（不访问外网）：需显式提供
/// <c>MUDADMIN_TEST_S3_ENDPOINT</c>（host:port，不带 scheme）、<c>MUDADMIN_TEST_S3_ACCESS_KEY</c>、
/// <c>MUDADMIN_TEST_S3_SECRET_KEY</c>、<c>MUDADMIN_TEST_S3_BUCKET</c> 四个环境变量。
/// 密钥只从环境变量读取，禁止写入仓库或测试配置。
/// </summary>
public sealed class OssS3EndpointTests
{
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name);

    /// <summary>端点已配置时返回 providers，否则返回 null（用例静默跳过，避免 CI 因缺环境变量变红）</summary>
    private static S3OssStorageProvider? TryCreateProvider()
    {
        var endpoint = Env("MUDADMIN_TEST_S3_ENDPOINT");
        var accessKey = Env("MUDADMIN_TEST_S3_ACCESS_KEY");
        var secretKey = Env("MUDADMIN_TEST_S3_SECRET_KEY");
        var bucket = Env("MUDADMIN_TEST_S3_BUCKET");

        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(accessKey)
            || string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(bucket))
        {
            return null;
        }

        var config = SysOssConfig.Create("minio", accessKey, secretKey, bucket,
            prefix: null, domain: null, endpoint: endpoint,
            isHttps: SystemConstants.No, region: null, status: SystemConstants.Yes,
            ext1: null, ext2: null, remark: "集成测试实端点");
        return new S3OssStorageProvider(config);
    }

    [Fact]
    public async Task S3实端点应完成上传读取预签名下载与删除闭环()
    {
        using var provider = TryCreateProvider();
        if (provider is null)
        {
            return; // 未配置实端点：跳过（见类注释）
        }

        var key = $"mudadmin-smoke/{DateTime.UtcNow:yyyyMMdd}/{Guid.NewGuid():N}.txt";
        var payload = Encoding.UTF8.GetBytes($"mudadmin s3 smoke {DateTime.UtcNow:O}");

        try
        {
            // 1. 上传（关闭 aws-chunked checksum，MinIO 才接受）
            using var upload = new MemoryStream(payload);
            var put = await provider.PutAsync(upload, key, "text/plain");
            Assert.Equal(key, put.Key);
            Assert.Equal(payload.Length, put.Size);

            // 2. 存在性与元数据
            Assert.True(await provider.ExistsAsync(key));

            // 3. 读回（内容与 Content-Type）
            var get = await provider.GetAsync(key);
            Assert.NotNull(get.Content);
            Assert.Equal(payload, get.Content!);
            Assert.Contains("text/plain", get.ContentType ?? string.Empty, StringComparison.OrdinalIgnoreCase);

            // 4. 预签名直链（私有桶不得走无签名直链）
            var presigned = await provider.GetPresignedUrlAsync(key, TimeSpan.FromMinutes(5));
            Assert.Contains("X-Amz-Signature", presigned, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("X-Amz-Expires", presigned, StringComparison.OrdinalIgnoreCase);

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            using var download = await http.GetAsync(presigned);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal(payload, await download.Content.ReadAsByteArrayAsync());

            // 5. 直链形态（path-style，无自定义域名）
            Assert.StartsWith("http://", put.Url, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(key, put.Url, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("minio", provider.ServiceName);
        }
        finally
        {
            await provider.DeleteAsync(key);
            Assert.False(await provider.ExistsAsync(key));
        }
    }
}
