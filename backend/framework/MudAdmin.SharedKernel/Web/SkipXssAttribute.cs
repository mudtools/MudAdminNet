namespace MudAdmin.SharedKernel.Web;

/// <summary>
/// 跳过 XSS 清洗的端点标记（对应源 XssFilter 的 excludeUrls）。
/// 适用于：上传/下载、SSE 长连接、Webhook 原文投递等不应改写报文的端点。
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class SkipXssAttribute : Attribute
{
}
