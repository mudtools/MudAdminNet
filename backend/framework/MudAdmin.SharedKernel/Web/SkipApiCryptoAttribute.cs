namespace MudAdmin.SharedKernel.Web;

/// <summary>
/// 跳过 API 加解密管道改写的端点标记。
/// 适用于 Webhook 等必须按网络原始字节验签、且响应保持明文的入口。
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class SkipApiCryptoAttribute : Attribute
{
}
