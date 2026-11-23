namespace RuoYi.SharedKernel.Web;

/// <summary>
/// API 接口加密标记（对应源 ruoyi-common-encrypt 的 @ApiEncrypt）：
/// 标注在动作方法上，由宿主 ApiCryptoMiddleware 消费——
/// - 请求：PUT/POST 必须携带 AES 密钥头（api-decrypt.headerFlag，默认 encrypt-key，RSA 加密的 AES 密钥），
///   中间件解密请求体后重新绑定为 JSON，源端不带头即拒绝（403「没有访问权限，请联系管理员授权」）；
/// - 响应：<see cref="Response"/> = true 时以新生成 AES 密钥加密响应体，并把 RSA 加密后的密钥经同一响应头归还。
/// 纯 BCL 元数据，与 OperLog/RepeatSubmit/RequirePermission 同类归 SharedKernel.Web。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ApiEncryptAttribute : Attribute
{
    /// <summary>是否加密响应体（源 @ApiEncrypt(response=true)；默认 false 仅解密请求）</summary>
    public bool Response { get; set; }
}