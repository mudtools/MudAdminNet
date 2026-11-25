using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// API 接口加解密中间件（对应源端 CryptoFilter + @ApiEncrypt，docs §3.4 第 6 级）：
/// 1) 请求解密（源 DecryptRequestBodyWrapper）：PUT/POST 且携带 AES 密钥头（api-decrypt.headerFlag，默认 encrypt-key）
///    → RSA 私钥解出 Base64(AES 密钥串) → Base64 解码还原 32 字符 AES 密钥 → AES 解密请求体 →
///    替换为可重复读取的 JSON 体（后续 RepeatSubmit/模型绑定读到的是明文）；
/// 2) 缺头拦截：PUT/POST 且动作标注 [ApiEncrypt] 但未带密钥头 → HTTP 200 + code 403「没有访问权限，请联系管理员授权」
///    （源端语义，防未实现加密的前端调用加密接口）；
/// 3) 响应加密（源 EncryptResponseBodyWrapper）：[ApiEncrypt(Response = true)] → 响应体以新生成 AES 密钥加密，
///    密钥经 RSA 公钥加密后随响应头 encrypt-key（并补 Access-Control-Expose-Headers）归还，前端持私钥解密。
/// 密码学与源端 hutool 完全对齐：AES-ECB/PKCS5Padding（= PKCS7）、RSA-ECB/PKCS1Padding、
/// 密文/密钥 Hex、Base64 自动识别（hutool SecureUtil.decode 语义）。
/// </summary>
public sealed class ApiCryptoMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ApiDecryptOptions _options;
    private readonly RSAParameters? _privateKeyParameters;
    private readonly RSAParameters? _publicKeyParameters;

    public ApiCryptoMiddleware(RequestDelegate next, IOptions<ApiDecryptOptions> options)
    {
        _next = next;
        _options = options.Value;
        if (!_options.Enabled)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(_options.PrivateKey))
        {
            using var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(Decode(_options.PrivateKey), out _);
            _privateKeyParameters = rsa.ExportParameters(true);
        }

        if (!string.IsNullOrWhiteSpace(_options.PublicKey))
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Decode(_options.PublicKey), out _);
            _publicKeyParameters = rsa.ExportParameters(false);
        }
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_options.Enabled
            || context.GetEndpoint()?.Metadata.GetMetadata<SkipApiCryptoAttribute>() is not null)
        {
            await _next(context);
            return;
        }

        var encrypted = ResolveApiEncrypt(context);
        var responseFlag = encrypted?.Response == true;

        // 1) 请求解密：源 CryptoFilter 仅处理 PUT/POST
        if (HttpMethods.IsPut(context.Request.Method) || HttpMethods.IsPost(context.Request.Method))
        {
            var headerKey = context.Request.Headers[_options.HeaderFlag].ToString();
            if (!string.IsNullOrEmpty(headerKey))
            {
                await DecryptRequestAsync(context, headerKey, context.RequestAborted);
            }
            else if (encrypted is not null)
            {
                // 2) 标注加密接口缺密钥头 → 403（HTTP 200 + 业务码，与全仓异常约定一致）
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsJsonAsync(
                    R.Fail(HttpStatus.Forbidden, "没有访问权限，请联系管理员授权"),
                    context.RequestAborted);
                return;
            }
        }

        if (!responseFlag)
        {
            await _next(context);
            return;
        }

        // 3) 响应加密：缓冲整包 → 加密 → 头归还 AES 密钥（RSA 公钥加密）
        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context);
        }
        catch
        {
            // 下游异常：还原 body，交由 UseExceptionHandler（管道最外层）统一写 R 错误体
            context.Response.Body = originalBody;
            throw;
        }

        // 生成 24 随机字节 → Base64 → 32 字符 AES 密钥（源 generateAesPassword）
        var aesKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));

        context.Response.Body = originalBody;
        // 密钥归还：RSA 公钥加密 Base64(AES 密钥串)（源 encryptByBase64 + encryptByRsa），并暴露给浏览器读取
        context.Response.Headers["Access-Control-Expose-Headers"] = _options.HeaderFlag;
        context.Response.Headers[_options.HeaderFlag] =
            RsaEncrypt(Convert.ToBase64String(Encoding.UTF8.GetBytes(aesKey)));
        var cipherText = AesEncrypt(buffer.GetBuffer(), 0, (int)buffer.Length, aesKey);
        context.Response.ContentLength = Encoding.UTF8.GetByteCount(cipherText);
        await context.Response.WriteAsync(cipherText, context.RequestAborted);
    }

    // ── 请求解密 ────────────────────────────────────────────────────

    private async Task DecryptRequestAsync(HttpContext context, string aesKeyHeader, CancellationToken ct)
    {
        // header = RSA 私钥解密(Base64(AES 密钥串)) → Base64 解码还原 AES 密钥串（源 DecryptRequestBodyWrapper）
        var decryptAes = RsaDecrypt(aesKeyHeader);
        var aesKey = Encoding.UTF8.GetString(Convert.FromBase64String(decryptAes));

        string cipherText;
        try
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
            cipherText = await reader.ReadToEndAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ServiceException("接口解密失败：读取请求体异常", ex);
        }
        // 旧请求体随后整体替换为明文 MemoryStream（writable:false），无需回绕；
        // 且 Kestrel 请求流不可 Seek，强置 Position 会抛 NotSupportedException。

        var bytes = AesDecrypt(cipherText, aesKey);
        context.Request.Body = new MemoryStream(bytes, writable: false);
        context.Request.ContentLength = bytes.Length;
        context.Request.ContentType = "application/json"; // 源 wrapper 固定为 JSON
    }

    // ── 注解解析 ────────────────────────────────────────────────────

    /// <summary>取端点元数据中的 [ApiEncrypt]；缺省回退 Action 反射（与 RepeatSubmit/OperLog 一致）</summary>
    private static ApiEncryptAttribute? ResolveApiEncrypt(HttpContext context)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata is null)
        {
            return null;
        }
        var actionLevel = metadata.GetMetadata<ApiEncryptAttribute>();
        if (actionLevel is not null)
        {
            return actionLevel;
        }
        return metadata.GetMetadata<ControllerActionDescriptor>()?.MethodInfo
            .GetCustomAttributes(typeof(ApiEncryptAttribute), true)
            .OfType<ApiEncryptAttribute>()
            .FirstOrDefault();
    }

    // ── 密码学（对齐 hutool SecureUtil）─────────────────────────────

    /// <summary>密文/密钥解码：全 Hex 字符按 Hex，否则按 Base64（源 SecureUtil.decode）</summary>
    private static byte[] Decode(string value)
        => value.Length > 0 && value.All(Uri.IsHexDigit)
            ? Convert.FromHexString(value)
            : Convert.FromBase64String(value);

    private static Aes CreateAes(string key)
    {
        var keyBytes = Encoding.UTF8.GetBytes(key);
        if (keyBytes.Length is not (16 or 24 or 32))
        {
            throw new ServiceException("接口解密失败：AES 密钥长度必须为 16/24/32 字符");
        }
        var aes = Aes.Create();
        aes.Key = keyBytes;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }

    private static string AesEncrypt(byte[] plain, int offset, int count, string key)
    {
        using var aes = CreateAes(key);
        using var encryptor = aes.CreateEncryptor();
        return Convert.ToBase64String(encryptor.TransformFinalBlock(plain, offset, count));
    }

    private static byte[] AesDecrypt(string cipher, string key)
    {
        try
        {
            using var aes = CreateAes(key);
            using var decryptor = aes.CreateDecryptor();
            var cipherBytes = Decode(cipher);
            return decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
        }
        catch (Exception ex) when (ex is not ServiceException)
        {
            throw new ServiceException("接口解密失败：请求体不是有效的加密数据", ex);
        }
    }

    private string RsaEncrypt(string plain)
    {
        using var rsa = CreateRsa(_publicKeyParameters ?? throw new InvalidOperationException("api-decrypt 缺少公钥"));
        var cipher = rsa.Encrypt(Encoding.UTF8.GetBytes(plain), RSAEncryptionPadding.Pkcs1);
        return Convert.ToBase64String(cipher);
    }

    private string RsaDecrypt(string cipher)
    {
        try
        {
            using var rsa = CreateRsa(_privateKeyParameters ?? throw new InvalidOperationException("api-decrypt 缺少私钥"));
            var plain = rsa.Decrypt(Decode(cipher), RSAEncryptionPadding.Pkcs1);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex)
        {
            throw new ServiceException("接口解密失败：AES 密钥解析失败，请确认客户端加密公钥与 api-decrypt.privateKey 配对", ex);
        }
    }

    private static RSA CreateRsa(RSAParameters parameters)
    {
        var rsa = RSA.Create();
        rsa.ImportParameters(parameters);
        return rsa;
    }
}

/// <summary>
/// 启动期密钥校验（对应源 CryptoFilter 构造即 validateRsaPublicKey/validateRsaPrivateKey）：
/// 启用时公/私钥必须可导入（X509/PKCS#8，Base64 或 Hex），失败即拒绝启动（§7.2 Options + IValidateOptions 语义）。
/// </summary>
public static class ApiCryptoKeyValidator
{
    public static void Validate(ApiDecryptOptions options)
    {
        if (!options.Enabled)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(options.PrivateKey))
        {
            throw new InvalidOperationException("api-decrypt 已启用但缺少 privateKey（请求解密私钥）");
        }
        if (string.IsNullOrWhiteSpace(options.PublicKey))
        {
            throw new InvalidOperationException("api-decrypt 已启用但缺少 publicKey（响应加密公钥）");
        }

        ValidateRsaKey(options.PrivateKey, "私钥");
        ValidateRsaKey(options.PublicKey, "公钥");
    }

    private static void ValidateRsaKey(string key, string kind)
    {
        try
        {
            var bytes = key.Length > 0 && key.All(Uri.IsHexDigit)
                ? Convert.FromHexString(key)
                : Convert.FromBase64String(key);
            if (kind == "私钥")
            {
                using var rsa = RSA.Create();
                rsa.ImportPkcs8PrivateKey(bytes, out _);
            }
            else
            {
                using var rsa = RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(bytes, out _);
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"api-decrypt RSA {kind} 格式错误（需 X509/PKCS#8 Base64 或 Hex）", ex);
        }
    }
}

/// <summary>
/// 中间件装配扩展：配置绑定 + 启动期密钥校验（§3.4 管道第 6 级，认证之前、显式 UseRouting 之后）。
/// </summary>
public static class ApiCryptoMiddlewareExtensions
{
    public static IApplicationBuilder UseApiCrypto(this IApplicationBuilder app)
    {
        var options = app.ApplicationServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiDecryptOptions>>().Value;
        ApiCryptoKeyValidator.Validate(options);
        return app.UseMiddleware<ApiCryptoMiddleware>();
    }
}