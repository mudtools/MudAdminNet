namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// API 接口加解密配置（对应源 api-decrypt 前缀 ApiDecryptProperties，仅 Web 宿主消费）。
/// 承载：
/// - HeaderFlag：AES 密钥头标识（默认 encrypt-key，源端同名默认）；
/// - PrivateKey：请求解密 RSA 私钥（PKCS#8，Base64 或 Hex，前端持对应公钥加密 AES 密钥）。
/// RSA 载荷 = Base64(AES 密钥串)，AES 密钥 = 24 随机字节 Base64（32 字符），
/// 请求体经 AES-CBC/PKCS7 加解密，载荷 = Base64(IV ‖ CipherText)。
/// 只保留请求方向：响应加密需要前端持有私钥，私钥随 JS 分发等于公开，故不提供。
/// 密钥仅放开发配置/用户机密（§7.3 密钥治理），生产务必更换。
/// </summary>
public sealed class ApiDecryptOptions
{
    /// <summary>是否启用全局接口加解密（源 api-decrypt.enabled；禁用即整链跳过）。
    /// 默认关闭：启用需要请求解密私钥，缺失时由启动自检拒绝启动。</summary>
    public bool Enabled { get; set; }

    /// <summary>AES 密钥头标识（源 headerFlag，默认 encrypt-key）</summary>
    public string HeaderFlag { get; set; } = "encrypt-key";

    /// <summary>请求解密私钥（RSA PKCS#8，Base64 或 Hex）</summary>
    public string? PrivateKey { get; set; }
}
