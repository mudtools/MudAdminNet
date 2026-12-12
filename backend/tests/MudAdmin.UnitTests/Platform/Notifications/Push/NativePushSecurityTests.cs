using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using MudAdmin.Platform.Notifications.Push;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Notifications.Push;

public class NativePushSecurityTests
{
    [Fact]
    public void ES256JWT应使用无填充base64url与固定宽度原始签名()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var now = new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.Zero);
            var jwt = NativePushJwt.CreateEs256Jwt(
                privateKey,
                new Dictionary<string, object?>
                {
                    ["iss"] = "team-id",
                    ["iat"] = now.ToUnixTimeSeconds(),
                    ["exp"] = now.AddHours(1).ToUnixTimeSeconds()
                },
                "key-id",
                now,
                TimeSpan.FromHours(1));

            var segments = jwt.Split('.');
            Assert.Equal(3, segments.Length);
            Assert.All(segments, segment => Assert.DoesNotContain('=', segment));
            Assert.DoesNotContain('+', jwt);
            Assert.DoesNotContain('/', jwt);

            using var header = JsonDocument.Parse(Decode(segments[0]));
            using var payload = JsonDocument.Parse(Decode(segments[1]));
            Assert.Equal("ES256", header.RootElement.GetProperty("alg").GetString());
            Assert.Equal("JWT", header.RootElement.GetProperty("typ").GetString());
            Assert.Equal("key-id", header.RootElement.GetProperty("kid").GetString());
            Assert.Equal(now.ToUnixTimeSeconds(), payload.RootElement.GetProperty("iat").GetInt64());
            Assert.Equal(now.AddHours(1).ToUnixTimeSeconds(),
                payload.RootElement.GetProperty("exp").GetInt64());

            var signature = Decode(segments[2]);
            Assert.Equal(64, signature.Length);
            var signingInput = Encoding.ASCII.GetBytes($"{segments[0]}.{segments[1]}");
            Assert.True(key.VerifyData(
                signingInput,
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        }
    }

    [Fact]
    public void JWT有效期超过一小时应拒绝()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => NativePushJwt.CreateEs256Jwt(
                privateKey,
                new Dictionary<string, object?>(),
                null,
                DateTimeOffset.UnixEpoch,
                TimeSpan.FromHours(2)));
        }
    }

    [Fact]
    public void 原生推送默认应关闭且使用固定配置节名()
    {
        var options = new NativePushOptions();

        Assert.Equal("NativePush", NativePushOptions.SectionName);
        Assert.False(options.Enabled);
        Assert.Equal("https://oauth2.googleapis.com/token", options.Fcm.TokenUri);
        Assert.Equal("api.push.apple.com", options.Apns.Host);
        Assert.False(options.Apns.UseSandbox);
    }

    [Fact]
    public void 关闭时即使配置不完整也应通过启动校验()
    {
        var validator = new NativePushOptionsValidator();

        var result = validator.Validate(null, new NativePushOptions
        {
            Enabled = false,
            Fcm = new NativePushFcmOptions { ProjectId = "invalid" }
        });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void 开启但两个供应商都未配置应拒绝启动()
    {
        var result = new NativePushOptionsValidator().Validate(null, new NativePushOptions { Enabled = true });

        Assert.False(result.Succeeded);
        Assert.Contains(result.Failures!, failure => failure.Contains("至少配置", StringComparison.Ordinal));
    }

    [Fact]
    public void 仅配置FCM应通过启动校验()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var result = new NativePushOptionsValidator().Validate(null,
                NativePushTestData.Options(privateKey, fcm: true, apns: false));

            Assert.True(result.Succeeded, string.Join(';', result.Failures ?? ["校验未提供失败信息"]));
        }
    }

    [Fact]
    public void 仅配置APNs应通过启动校验()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var result = new NativePushOptionsValidator().Validate(null,
                NativePushTestData.Options(privateKey, fcm: false, apns: true));

            Assert.True(result.Succeeded, string.Join(';', result.Failures ?? ["校验未提供失败信息"]));
        }
    }

    [Fact]
    public void 已声明供应商但凭证不完整应拒绝启动()
    {
        var result = new NativePushOptionsValidator().Validate(null, new NativePushOptions
        {
            Enabled = true,
            Fcm = new NativePushFcmOptions { ProjectId = "demo-project" }
        });

        Assert.False(result.Succeeded);
        Assert.Contains(result.Failures!, failure => failure.Contains("ClientEmail", StringComparison.Ordinal));
        Assert.Contains(result.Failures!, failure => failure.Contains("PrivateKey", StringComparison.Ordinal));
    }

    [Fact]
    public void FCM项目编号含路径字符应拒绝启动()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var options = NativePushTestData.Options(privateKey, apns: false);
            options.Fcm.ProjectId = "demo/project";

            var result = new NativePushOptionsValidator().Validate(null, options);

            Assert.False(result.Succeeded);
            Assert.Contains(result.Failures!, failure => failure.Contains("ProjectId", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void APNs主题含非法字符应拒绝启动()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var options = NativePushTestData.Options(privateKey, fcm: false);
            options.Apns.BundleId = "com.example.bad topic";

            var result = new NativePushOptionsValidator().Validate(null, options);

            Assert.False(result.Succeeded);
            Assert.Contains(result.Failures!, failure => failure.Contains("BundleId", StringComparison.Ordinal));
        }
    }

    private static byte[] Decode(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        var padding = (4 - normalized.Length % 4) % 4;
        return Convert.FromBase64String(normalized + new string('=', padding));
    }
}