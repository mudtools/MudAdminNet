namespace MudAdmin.SharedKernel.Web;

/// <summary>
/// API 接口加密标记（对应源端 @ApiEncrypt）：
/// 标注在动作方法上，由宿主 ApiCryptoMiddleware 消费——
/// PUT/POST 必须携带 AES 密钥头（api-decrypt.headerFlag，默认 encrypt-key，RSA 加密的 AES 密钥），
/// 中间件解密请求体后重新绑定为 JSON；缺头即拒绝（403「没有访问权限，请联系管理员授权」）。
/// 不提供响应加密：前端只持有公钥，私钥随 JS 分发时响应加密无保密性。
/// 纯 BCL 元数据，与 OperLog/RepeatSubmit/RequirePermission 同类归 SharedKernel.Web。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ApiEncryptAttribute : Attribute
{
}
