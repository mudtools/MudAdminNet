using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Platform.Notifications.Push;

/// <summary>FCM 与 APNs 共用的 ES256 JWT 签名实现。</summary>
internal static class NativePushJwt
{
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(1);

    /// <summary>JWT 头部与载荷序列化选项（camelCase + 忽略 null）</summary>
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public static string CreateEs256Jwt(
        string privateKey,
        IReadOnlyDictionary<string, object?> claims,
        string? keyId,
        DateTimeOffset now,
        TimeSpan lifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(privateKey);
        ArgumentNullException.ThrowIfNull(claims);
        if (lifetime <= TimeSpan.Zero || lifetime > MaxLifetime)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "JWT 有效期必须大于零且不超过一小时");
        }

        using var key = CreatePrivateKey(privateKey);
        var header = new Dictionary<string, string>
        {
            ["alg"] = "ES256",
            ["typ"] = "JWT"
        };
        if (!string.IsNullOrWhiteSpace(keyId))
        {
            header["kid"] = keyId;
        }

        var encodedHeader = EncodeSegment(JsonSerializer.SerializeToUtf8Bytes(header, JsonOptions));
        var encodedPayload = EncodeSegment(JsonSerializer.SerializeToUtf8Bytes(claims, JsonOptions));
        var signingInput = Encoding.ASCII.GetBytes($"{encodedHeader}.{encodedPayload}");
        var signature = key.SignData(
            signingInput,
            0,
            signingInput.Length,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        return $"{encodedHeader}.{encodedPayload}.{EncodeSegment(signature)}";
    }

    public static ECDsa CreatePrivateKey(string privateKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(privateKey);
        var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(privateKey);
            if (key.KeySize != 256)
            {
                throw new CryptographicException("原生推送私钥必须使用 P-256 曲线");
            }

            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private static string EncodeSegment(byte[] value)
        => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}