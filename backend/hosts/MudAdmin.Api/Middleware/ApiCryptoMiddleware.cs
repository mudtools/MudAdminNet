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
///    （源端语义，防未实现加密的前端调用加密接口）。
/// 密码学：AES-CBC/PKCS7（每次随机 IV，载荷 Base64(IV ‖ CipherText)）、RSA-ECB/PKCS1Padding、
/// 密文/密钥 Hex、Base64 自动识别（hutool SecureUtil.decode 语义）。
/// 响应方向不提供加密：私钥随浏览器 JS 分发时响应加密没有保密性可言，故只保留请求加密。
/// </summary>
public sealed class ApiCryptoMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ApiDecryptOptions _options;
    private readonly RSAParameters? _privateKeyParameters;

    /// <summary>CBC 模式 IV 长度（字节）</summary>
    private const int IvByteLength = 16;

    /// <summary>
    /// 旧版 ECB 客户端提示：请求加密已由 ECB 升级为 CBC + 随机 IV（docs/frontend-split-remediation-plan.md D2），
    /// 密文格式不向前兼容，前后端必须同批升级；该提示只用于把排障指向"客户端版本"而不是"密文损坏"。
    /// </summary>
    private const string LegacyEcbMessage =
        "接口解密失败：客户端仍在使用旧版 ECB 请求加密（当前为 CBC + 随机 IV），请将前端/移动端与后端同批升级（浏览器需强制刷新以丢弃旧构建）";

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
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_options.Enabled
            || context.GetEndpoint()?.Metadata.GetMetadata<SkipApiCryptoAttribute>() is not null)
        {
            await _next(context);
            return;
        }

        // 请求解密：源 CryptoFilter 仅处理 PUT/POST
        if (HttpMethods.IsPut(context.Request.Method) || HttpMethods.IsPost(context.Request.Method))
        {
            var headerKey = context.Request.Headers[_options.HeaderFlag].ToString();
            if (!string.IsNullOrEmpty(headerKey))
            {
                await DecryptRequestAsync(context, headerKey, context.RequestAborted);
            }
            else if (ResolveApiEncrypt(context) is not null)
            {
                // 标注加密接口缺密钥头 → 403（HTTP 200 + 业务码，与全仓异常约定一致）
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsJsonAsync(
                    R.Fail(HttpStatus.Forbidden, "没有访问权限，请联系管理员授权"),
                    context.RequestAborted);
                return;
            }
        }

        await _next(context);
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
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }

    private static byte[] AesDecrypt(string cipher, string key)
    {
        byte[] payload;
        try
        {
            payload = Decode(cipher);
        }
        catch (Exception ex) when (ex is not ServiceException)
        {
            throw new ServiceException("接口解密失败：请求体不是有效的加密数据", ex);
        }

        if (payload.Length <= IvByteLength)
        {
            throw IsLegacyEcbPayload(payload, key)
                ? new ServiceException(LegacyEcbMessage)
                : new ServiceException("接口解密失败：密文缺少 IV 前缀");
        }

        try
        {
            using var aes = CreateAes(key);
            aes.IV = payload[..IvByteLength];
            using var decryptor = aes.CreateDecryptor();
            return decryptor.TransformFinalBlock(payload, IvByteLength, payload.Length - IvByteLength);
        }
        catch (CryptographicException ex) when (IsLegacyEcbPayload(payload, key))
        {
            // 旧版 ECB 客户端（升级前构建的前端/APP、或后端未同步升级）与新后端混用：
            // 给出可执行提示，否则只会表现为"密文无效"这种无从下手的信息。
            throw new ServiceException(LegacyEcbMessage, ex);
        }
        catch (Exception ex) when (ex is not ServiceException)
        {
            throw new ServiceException("接口解密失败：请求体不是有效的加密数据", ex);
        }
    }

    /// <summary>
    /// 旧版 ECB 请求密文判定：仅用于把"格式不匹配"和"密文损坏"区分开，不参与解密路径。
    /// 判定条件＝长度是 16 的整数倍、用同一把会话密钥按 ECB 能解出合法 PKCS7、且明文首字符是 JSON 起始符。
    /// </summary>
    private static bool IsLegacyEcbPayload(byte[] payload, string key)
    {
        if (payload.Length == 0 || payload.Length % 16 != 0)
        {
            return false;
        }

        try
        {
            using var aes = CreateAes(key);
            aes.Mode = CipherMode.ECB;
            using var decryptor = aes.CreateDecryptor();
            var plain = decryptor.TransformFinalBlock(payload, 0, payload.Length);
            return plain.Length > 0 && plain[0] is (byte)'{' or (byte)'[';
        }
        catch (CryptographicException)
        {
            return false;
        }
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
/// 启动期密钥校验（对应源 CryptoFilter 构造即 validateRsaPrivateKey）：
/// 启用时私钥必须可导入（PKCS#8，Base64 或 Hex），失败即拒绝启动（§7.2 Options + IValidateOptions 语义）。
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

        ValidateRsaKey(options.PrivateKey);
    }

    private static void ValidateRsaKey(string key)
    {
        try
        {
            var bytes = key.Length > 0 && key.All(Uri.IsHexDigit)
                ? Convert.FromHexString(key)
                : Convert.FromBase64String(key);
            using var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(bytes, out _);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("api-decrypt RSA 私钥格式错误（需 PKCS#8 Base64 或 Hex）", ex);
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
