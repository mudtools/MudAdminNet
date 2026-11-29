using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Middleware;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.IntegrationTests;

/// <summary>
/// API 接口加解密中间件测试（对应源端 CryptoFilter + @ApiEncrypt，docs §3.4 第 6 级）：
/// 请求解密往返 / 缺头 403 业务码 / 头驱动解密（未标注也按头解密）/ 透传 / 响应加密往返 /
/// GET 不触发请求解密 / 开关禁用整链透传 / 启动期密钥校验 / 源端开发密钥对跨向兼容（plus-ui 开箱契约）。
/// 密码学与 hutool 对齐：AES-ECB/PKCS7（=PKCS5）、RSA-ECB/PKCS1、密文与密钥 Base64。
/// </summary>
public class ApiCryptoMiddlewareTests
{
    // ── 源端开发密钥对（源端 application.yml api-decrypt，与 plus-ui 内置前端密钥配对）──
    // 旋转密钥时必须与本文件常量、appsettings.json 的 ApiDecrypt 节三方同步。
    private const string ServerPublicKey =
        "MIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQDm6u8q8X78onmbU4wGMq3b4ufbWE18YzuWo5jwkUlwWPTPcENbZYtveyTepp2Od1CTDcjhTUmVYvFkhaCF46UfOxZrwoSZc3jf3WXXd0hLOPBHuulynknj2KsWvKDuRig7J2o4KbDhyl0nnlUiMrIiD0tv1rBKpNCJ/T+MN0bERQIDAQAB";
    private const string ServerPrivateKey =
        "MIICdwIBADANBgkqhkiG9w0BAQEFAASCAmEwggJdAgEAAoGBAO8QO5Eg4zehk9aP1SShzmlCSVHg8Ufr9yWeN4WqMMsiAPJC+PGGCoBlAD4T14Pqq7oWxc+Yrx2Nwv6eHdwUfPilfjveMO87dK977zIvdVFDSfalGBDZrTUwmzL5bBNkIFhZ/RWctEi8A1ShZCDL2/P3irtVrjh2DsDX/cgJ/7EDAgMBAAECgYEAhNZAQyRDHWZq/45soS5Hw7VRiG21pIE5k22W7G7lLfp3DCaqrYoNy8pTmCruVh7PzVdaE0CEDaf38gNqFCBOT8iTFQiYV3am4W3hsEQM5wmVBeTvCM5P2jsaaBQbqmneRjiZVbs6ha205JSho1Oc85NbaZa8gFVjwZgZWJrbzgECQQD/iZWhkRPtbdeai/Xk7D/eIXKh1Gxid0rWKQq8ikxbaiergn47XzNKrpROVyka3Gn85o7jJphgxp99R3r8sH71AkEA738Dn7xs+I4Y+MLa2EcT78JG3f/VhlWS/ks3qGJ2dfqwS7ntnmf5Q+2Xw+9UcuiK/TxD8K/0inSCkIMeWBOFFwJBAIoTebq3faEJfTqQ7ekojsokIKC4+2epNdLKknaV8/RhQ9Y0yKikJD7yXkiGaDuPZeW1Xvf2XtfL+1niSd5IMBECQDCOOMbe5dzyuj9dCg+FQZZ/dey2XK0Slm22BD/ATrIWtD12IaXXAKNz/Sv9TsrJOLykxkV69wJHIt13p+RFeNsCQGn5XGRn4ZCRVCesJYXyx29MTqkl8sD/gzYcURTZYjHqX2EvtvAyC6gBm9H0EbxmHIi4Oq0tITzklCXj5SpvBEw=";
    private const string ClientPublicKey =
        "MIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQDvEDuRIOM3oZPWj9Ukoc5pQklR4PFH6/clnjeFqjDLIgDyQvjxhgqAZQA+E9eD6qu6FsXPmK8djcL+nh3cFHz4pX473jDvO3Sve+8yL3VRQ0n2pRgQ2a01MJsy+WwTZCBYWf0VnLRIvANUoWQgy9vz94q7Va44dg7A1/3ICf+xAwIDAQAB";
    private const string ClientPrivateKey =
        "MIICdgIBADANBgkqhkiG9w0BAQEFAASCAmAwggJcAgEAAoGBAObq7yrxfvyieZtTjAYyrdvi59tYTXxjO5ajmPCRSXBY9M9wQ1tli297JN6mnY53UJMNyOFNSZVi8WSFoIXjpR87FmvChJlzeN/dZdd3SEs48Ee66XKeSePYqxa8oO5GKDsnajgpsOHKXSeeVSIysiIPS2/WsEqk0In9P4w3RsRFAgMBAAECgYBiMEWwce24SPICnRzuScBpvmsudrbEDIH7BOd0a6LZlcnLJwZNJ7mJlshPsHNQb+WgEf135+BBGEhioPtn0yuTdEuKP4kB9UdYUKiayWCoWhJpesv7sAD4RDClV7dhuV+gcd1AXD+YzyRIPbGm0VC2U+4q8/+UPRpVjqskbLVTgQJBAPRpou7g3S8n4XB527kq0D8I3+ZYwMxZhszwhrCDpJU319+ucmpLVwYIzDmZVeID2QQdUaDfIEViFHu95xDrGiUCQQDx3YOKn3yaEctk/ERVn7hDAyAXUbd8/pv2b24/M/l1ZevlsFem8U4Jk5Mu64t3z3YGJoymEjQmbucwT01iKhehAkEAxlnccsRmfFh/KkqauKE4M4++NTAd9zlInpUsmZ+cN8UEGnF2RTEzRKBrLOt1uWCqBB7PGiE6DVTVjr7FAQPrSQJAT5yeY87DcONSk9cFlzmPqV8p/QME5rvYEnHzVBKDlkUKNPyqnWToTvaoh9U4fyNmsfeWbEOprszqhFhWHG3GgQJAK8+ynmyFhaw63+Hx2KU5zR4hVuQso2IzrEurGxCxybV6mR7VBerb4502+EPx3PmOgxQL+niUFhcMWxcvBFP9+A==";

    private static ApiDecryptOptions DevOptions(bool enabled = true) => new()
    {
        Enabled = enabled,
        HeaderFlag = "encrypt-key",
        PublicKey = ServerPublicKey,
        PrivateKey = ServerPrivateKey
    };

    // ── 上下文装配 ────────────────────────────────────────────────────

    private static DefaultHttpContext NewContext(string method, ApiDecryptOptions options,
        ApiEncryptAttribute? attribute, byte[]? body, string? encryptKeyHeader)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = "/system/user";
        context.Request.ContentType = "application/json";
        if (body is not null)
        {
            context.Request.ContentLength = body.Length;
            context.Request.Body = new MemoryStream(body);
        }
        context.Response.Body = new MemoryStream();

        if (attribute is not null)
        {
            var descriptor = new ControllerActionDescriptor
            {
                ControllerTypeInfo = typeof(ApiCryptoMiddlewareTests).GetTypeInfo(),
                ActionName = "Test"
            };
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
                new EndpointMetadataCollection(attribute, descriptor), "api-crypto-test"));
        }

        if (encryptKeyHeader is not null)
        {
            context.Request.Headers[options.HeaderFlag] = encryptKeyHeader;
        }
        return context;
    }

    private static ApiCryptoMiddleware BuildMiddleware(ApiDecryptOptions options,
        List<string>? capturedBodies = null, RequestDelegate? downstream = null)
    {
        downstream ??= async ctx => await ctx.Response.WriteAsync("ok");
        RequestDelegate pipeline = async ctx =>
        {
            if (capturedBodies is not null)
            {
                using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8, leaveOpen: true);
                capturedBodies.Add(await reader.ReadToEndAsync());
            }
            await downstream(ctx);
        };
        return new ApiCryptoMiddleware(pipeline, Options.Create(options));
    }

    private static string ReadResponseBody(HttpResponse response)
    {
        response.Body.Position = 0;
        return new StreamReader(response.Body, Encoding.UTF8, leaveOpen: true).ReadToEnd();
    }

    // ── 客户端密码学（镜像 plus-ui hutool 语义）────────────────────────

    private static string GenerateAesKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));

    private static string AesEncrypt(string plain, string key)
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(key);
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        var raw = Encoding.UTF8.GetBytes(plain);
        return Convert.ToBase64String(encryptor.TransformFinalBlock(raw, 0, raw.Length));
    }

    private static string AesDecrypt(string cipher, string key)
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(key);
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        var data = Convert.FromBase64String(cipher);
        return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(data, 0, data.Length));
    }

    /// <summary>请求密钥头 = Base64(RSA 公钥加密(Base64(AES 密钥串)))（源 encryptByBase64 + encryptByRsa）</summary>
    private static string EncryptKeyHeader(string aesKey, string publicKey)
    {
        var base64Key = Convert.ToBase64String(Encoding.UTF8.GetBytes(aesKey));
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        return Convert.ToBase64String(
            rsa.Encrypt(Encoding.UTF8.GetBytes(base64Key), RSAEncryptionPadding.Pkcs1));
    }

    /// <summary>响应密钥头 → RSA 私钥解密 → Base64 解码 → AES 密钥串（前端侧）</summary>
    private static string DecryptKeyHeader(string header, string privateKey)
    {
        using var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKey), out _);
        var base64Key = Encoding.UTF8.GetString(
            rsa.Decrypt(Convert.FromBase64String(header), RSAEncryptionPadding.Pkcs1));
        return Encoding.UTF8.GetString(Convert.FromBase64String(base64Key));
    }

    // ── 请求解密往返 ──────────────────────────────────────────────────

    [Fact]
    public async Task 加密接口携带密钥头_请求体解密为明文下游可见()
    {
        const string plain = "{\"userName\":\"admin\",\"password\":\"a12345678\"}";
        var options = DevOptions();
        var aesKey = GenerateAesKey();

        var capturedBodies = new List<string>();
        var middleware = BuildMiddleware(options, capturedBodies);
        var context = NewContext("POST", options, new ApiEncryptAttribute(),
            Encoding.UTF8.GetBytes(AesEncrypt(plain, aesKey)),
            EncryptKeyHeader(aesKey, ClientPublicKey));

        await middleware.InvokeAsync(context);

        Assert.Single(capturedBodies);
        Assert.Equal(plain, capturedBodies[0]);
        Assert.Equal("application/json", context.Request.ContentType);
        Assert.Equal(Encoding.UTF8.GetByteCount(plain), context.Request.ContentLength);
        Assert.Equal(200, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task 加密接口缺密钥头_应返回业务码403_并透传下游不执行(string method)
    {
        var options = DevOptions();
        var executed = false;
        var middleware = BuildMiddleware(options, downstream: _ =>
        {
            executed = true;
            return Task.CompletedTask;
        });
        var context = NewContext(method, options, new ApiEncryptAttribute(),
            Encoding.UTF8.GetBytes("{\"a\":1}"), encryptKeyHeader: null);

        await middleware.InvokeAsync(context);

        Assert.False(executed);
        Assert.Equal(200, context.Response.StatusCode); // HTTP 200 + 业务码，全仓错误约定
        var body = ReadResponseBody(context.Response);
        Assert.Contains("\"code\":403", body);
        Assert.Contains("没有访问权限，请联系管理员授权", body);
    }

    // ── 透传与头驱动 ──────────────────────────────────────────────────

    [Fact]
    public async Task 未标注接口无密钥头_请求体原样透传()
    {
        const string raw = "{\"userName\":\"admin\",\"password\":\"a12345678\"}";
        var options = DevOptions();
        var capturedBodies = new List<string>();
        var middleware = BuildMiddleware(options, capturedBodies);
        var context = NewContext("POST", options, attribute: null,
            Encoding.UTF8.GetBytes(raw), encryptKeyHeader: null);

        await middleware.InvokeAsync(context);

        Assert.Equal([raw], capturedBodies);
        Assert.Equal("ok", ReadResponseBody(context.Response));
    }

    [Fact]
    public async Task 携带密钥头的未标注接口_同样按头解密()
    {
        // 源 CryptoFilter 判定仅看“POST/PUT + 密钥头”，与 @ApiEncrypt 标注无关
        const string plain = "{\"userName\":\"admin\"}";
        var options = DevOptions();
        var aesKey = GenerateAesKey();
        var capturedBodies = new List<string>();
        var middleware = BuildMiddleware(options, capturedBodies);
        var context = NewContext("POST", options, attribute: null,
            Encoding.UTF8.GetBytes(AesEncrypt(plain, aesKey)),
            EncryptKeyHeader(aesKey, ClientPublicKey));

        await middleware.InvokeAsync(context);

        Assert.Equal([plain], capturedBodies);
    }

    [Fact]
    public async Task GET携带密钥头_不触发请求解密_且缺头不403()
    {
        var options = DevOptions();
        var aesKey = GenerateAesKey();
        var capturedBodies = new List<string>();
        var middleware = BuildMiddleware(options, capturedBodies);

        // 带密钥头：GET 不解密 → 下游收到原样密文
        var contextWithHeader = NewContext("GET", options, new ApiEncryptAttribute(),
            Encoding.UTF8.GetBytes(AesEncrypt("{\"a\":1}", aesKey)),
            EncryptKeyHeader(aesKey, ClientPublicKey));
        await middleware.InvokeAsync(contextWithHeader);
        Assert.Single(capturedBodies);
        Assert.NotEqual("{\"a\":1}", capturedBodies[0]);

        // 不带密钥头：GET 也不 403（仅 POST/PUT 受限）
        var contextNoHeader = NewContext("GET", options, new ApiEncryptAttribute(),
            Encoding.UTF8.GetBytes("{\"a\":1}"), encryptKeyHeader: null);
        await middleware.InvokeAsync(contextNoHeader);
        Assert.Equal(2, capturedBodies.Count);
        Assert.Equal("{\"a\":1}", capturedBodies[1]);
    }

    // ── 响应加密往返 ──────────────────────────────────────────────────

    [Fact]
    public async Task 标注Response_响应体加密且RSA密钥头归还()
    {
        const string payload = "{\"code\":200,\"msg\":\"操作成功\",\"data\":null}";
        var options = DevOptions();
        var middleware = BuildMiddleware(options, downstream: async ctx =>
        {
            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.WriteAsync(payload);
        });
        var context = NewContext("GET", options, new ApiEncryptAttribute { Response = true },
            body: null, encryptKeyHeader: null);

        await middleware.InvokeAsync(context);

        var header = context.Response.Headers[options.HeaderFlag].ToString();
        Assert.False(string.IsNullOrEmpty(header));
        Assert.Equal("encrypt-key", context.Response.Headers["Access-Control-Expose-Headers"]);

        var aesKey = DecryptKeyHeader(header, ClientPrivateKey);
        Assert.Equal(32, aesKey.Length);
        Assert.Equal(payload, AesDecrypt(ReadResponseBody(context.Response), aesKey));
    }

    [Fact]
    public async Task 未标注Response_响应体透传且无密钥头()
    {
        const string payload = "{\"code\":200,\"msg\":\"ok\",\"data\":null}";
        var options = DevOptions();
        var middleware = BuildMiddleware(options, downstream: async ctx =>
            await ctx.Response.WriteAsync(payload));
        var context = NewContext("POST", options, attribute: null,
            Encoding.UTF8.GetBytes("{\"a\":1}"), encryptKeyHeader: null);

        await middleware.InvokeAsync(context);

        Assert.Equal(payload, ReadResponseBody(context.Response));
        Assert.False(context.Response.Headers.ContainsKey(options.HeaderFlag));
    }

    // ── 开关禁用 ──────────────────────────────────────────────────────

    [Fact]
    public async Task 开关禁用_整链透传_不403不响应加密()
    {
        const string raw = "{\"userName\":\"admin\"}";
        const string payload = "{\"code\":200,\"msg\":\"ok\",\"data\":null}";
        var options = DevOptions(enabled: false);
        var capturedBodies = new List<string>();
        var middleware = BuildMiddleware(options, capturedBodies, downstream: async ctx =>
            await ctx.Response.WriteAsync(payload));

        // 标注 Response=true + 携带密钥头：全部按明文处理
        var context = NewContext("POST", options, new ApiEncryptAttribute { Response = true },
            Encoding.UTF8.GetBytes(raw), EncryptKeyHeader(GenerateAesKey(), ClientPublicKey));

        await middleware.InvokeAsync(context);

        Assert.Equal([raw], capturedBodies);
        Assert.Equal(payload, ReadResponseBody(context.Response));
        Assert.False(context.Response.Headers.ContainsKey(options.HeaderFlag));
    }

    // ── 异常路径 ──────────────────────────────────────────────────────

    [Fact]
    public async Task 密钥头RSA解密失败_抛服务异常()
    {
        var options = DevOptions();
        var middleware = BuildMiddleware(options);
        var context = NewContext("POST", options, new ApiEncryptAttribute(),
            Encoding.UTF8.GetBytes("whatever"), encryptKeyHeader: "aWFudmFsaWQ=");

        var ex = await Assert.ThrowsAsync<ServiceException>(
            () => middleware.InvokeAsync(context));
        Assert.Contains("AES 密钥解析失败", ex.Message);
    }

    [Fact]
    public async Task AES密钥长度非16或24或32_抛服务异常()
    {
        var options = DevOptions();
        var middleware = BuildMiddleware(options);
        // 8 字符密钥 → RSA(Base64("12345678")) 头合法，但 AES 密钥长度不合法
        var context = NewContext("POST", options, new ApiEncryptAttribute(),
            Encoding.UTF8.GetBytes("some-body"), EncryptKeyHeader("12345678", ClientPublicKey));

        var ex = await Assert.ThrowsAsync<ServiceException>(
            () => middleware.InvokeAsync(context));
        Assert.Contains("AES 密钥长度", ex.Message);
    }

    // ── 源端密钥对兼容（plus-ui 开箱契约）────────────────────────────

    [Fact]
    public void 源端密钥对_请求方向与响应方向跨向配对()
    {
        // 请求方向：前端加密公钥(ClientPublicKey) → 服务端请求解密私钥(ServerPrivateKey)
        var requestKey = GenerateAesKey();
        Assert.Equal(requestKey, DecryptKeyHeader(EncryptKeyHeader(requestKey, ClientPublicKey), ServerPrivateKey));

        // 响应方向：服务端响应加密公钥(ServerPublicKey) → 前端解密私钥(ClientPrivateKey)
        var responseKey = GenerateAesKey();
        Assert.Equal(responseKey, DecryptKeyHeader(EncryptKeyHeader(responseKey, ServerPublicKey), ClientPrivateKey));
    }

    [Theory]
    [InlineData("admin/.env.development", "VITE_GLOB_RSA_PUBLIC_KEY", "VITE_GLOB_RSA_PRIVATE_KEY")]
    [InlineData("home/.env.development", "VITE_BIZ_RSA_PUBLIC_KEY", "VITE_BIZ_RSA_PRIVATE_KEY")]
    [InlineData("app/.env.development", "VITE_RSA_PUBLIC_KEY", "VITE_RSA_PRIVATE_KEY")]
    public void 真实开发配置_三端请求与响应加密链路均可往返(
        string envPath, string publicKeyName, string privateKeyName)
    {
        var options = LoadDevelopmentOptions();
        Assert.True(options.Enabled);
        var clientPublicKey = ReadEnvValue(envPath, publicKeyName);
        var clientPrivateKey = ReadEnvValue(envPath, privateKeyName);
        var aesKey = GenerateAesKey();

        Assert.Equal(aesKey,
            DecryptKeyHeader(EncryptKeyHeader(aesKey, clientPublicKey), options.PrivateKey!));
        Assert.Equal(aesKey,
            DecryptKeyHeader(EncryptKeyHeader(aesKey, options.PublicKey!), clientPrivateKey));
    }

    private static ApiDecryptOptions LoadDevelopmentOptions()
    {
        var path = Path.Combine(FindRepositoryRoot(), "backend", "hosts", "MudAdmin.Api",
            "appsettings.Development.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        var section = document.RootElement.GetProperty("ApiDecrypt");
        return new ApiDecryptOptions
        {
            Enabled = section.GetProperty("Enabled").GetBoolean(),
            PublicKey = section.GetProperty("PublicKey").GetString(),
            PrivateKey = section.GetProperty("PrivateKey").GetString()
        };
    }

    private static string ReadEnvValue(string relativePath, string key)
    {
        var path = Path.Combine(FindRepositoryRoot(), "frontend", relativePath);
        var prefix = $"{key}=";
        var line = File.ReadLines(path).FirstOrDefault(item =>
            item.StartsWith(prefix, StringComparison.Ordinal));
        if (line is null)
        {
            throw new FileNotFoundException($"开发环境配置缺少 {key}", path);
        }
        return line[prefix.Length..].Trim();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根");
    }

    // ── 启动期密钥校验 ────────────────────────────────────────────────

    [Fact]
    public void 启动期校验_接受源端开发密钥对()
    {
        ApiCryptoKeyValidator.Validate(DevOptions());
    }

    [Fact]
    public void 启动期校验_非法密钥格式_拒绝启动()
    {
        var badPublic = DevOptions();
        badPublic.PublicKey = "bm90LWEta2V5"; // "not-a-key"
        Assert.Throws<InvalidOperationException>(() => ApiCryptoKeyValidator.Validate(badPublic));

        var badPrivate = DevOptions();
        badPrivate.PrivateKey = "bm90LWEta2V5";
        Assert.Throws<InvalidOperationException>(() => ApiCryptoKeyValidator.Validate(badPrivate));
    }

    [Fact]
    public void 启动期校验_启用但缺密钥_拒绝启动()
    {
        var missing = DevOptions();
        missing.PrivateKey = null;
        Assert.Throws<InvalidOperationException>(() => ApiCryptoKeyValidator.Validate(missing));

        missing = DevOptions();
        missing.PublicKey = null;
        Assert.Throws<InvalidOperationException>(() => ApiCryptoKeyValidator.Validate(missing));
    }

    [Fact]
    public void 启动期校验_禁用时_不要求密钥()
    {
        var disabled = DevOptions(enabled: false);
        disabled.PrivateKey = null;
        disabled.PublicKey = null;
        ApiCryptoKeyValidator.Validate(disabled); // 不抛
    }
}