using System.Text.Json;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.OperLog;

/// <summary>
/// 操作日志失败判定协议（唯一读写入口）：显式标记优先，响应信封与 HTTP 状态码兜底。
/// 标记写入 HttpContext.Items 的既有键，首个非空标记优先，避免兜底覆盖更具体的业务原因。
/// </summary>
public static class OperLogOutcome
{
    /// <summary>客户端中断的统一失败文案</summary>
    public const string ClientAbortMessage = "客户端已中断请求（超时或主动取消）";

    /// <summary>写入失败标记；已存在非空标记时保留先写入的原因</summary>
    public static void MarkFailure(HttpContext context, string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (context.Items.TryGetValue(OperLogConstants.ErrorItemKey, out var existing)
            && existing is string marked && !string.IsNullOrWhiteSpace(marked))
        {
            return;
        }

        context.Items[OperLogConstants.ErrorItemKey] = message;
    }

    /// <summary>标记客户端中断（超时、关闭页面、网络切换取消）</summary>
    public static void MarkClientAbort(HttpContext context) => MarkFailure(context, ClientAbortMessage);

    /// <summary>
    /// 解析最终成败：显式标记 → 捕获的响应信封（数字 code 非 200 且带 msg）→ HTTP 状态码 → 成功。
    /// </summary>
    public static (int Status, string? ErrorMsg) Resolve(HttpContext context, int statusCode, string? capturedBody)
    {
        if (context.Items.TryGetValue(OperLogConstants.ErrorItemKey, out var marked)
            && marked is string mark && !string.IsNullOrWhiteSpace(mark))
        {
            return (1, mark);
        }

        if (TryReadEnvelopeFailure(capturedBody, out var envelopeMessage))
        {
            return (1, envelopeMessage);
        }

        if (statusCode >= 400)
        {
            return (1, FallbackMessage(statusCode));
        }

        return (0, null);
    }

    /// <summary>失败原因兜底文案（状态码/业务码无消息时使用）</summary>
    public static string FallbackMessage(int code) => code switch
    {
        400 => "请求参数校验失败",
        401 => "未认证或登录已过期",
        403 => "没有访问权限",
        404 => "请求地址不存在",
        405 => "请求方法不允许",
        413 => "请求体过大",
        429 => "请求过于频繁",
        601 => "操作未完成",
        >= 500 => "服务端处理异常",
        _ => "操作失败"
    };

    private static bool TryReadEnvelopeFailure(string? body, out string message)
    {
        message = string.Empty;
        if (string.IsNullOrWhiteSpace(body))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            // 必须同时带数字 code 与 msg 属性，避免把业务数据中的同名 code 误判为响应信封
            if (!root.TryGetProperty("code", out var codeElement)
                || codeElement.ValueKind != JsonValueKind.Number
                || !codeElement.TryGetInt32(out var code)
                || !root.TryGetProperty("msg", out var msgElement))
            {
                return false;
            }

            if (code == HttpStatus.Success)
            {
                return false;
            }

            var msg = msgElement.ValueKind == JsonValueKind.String ? msgElement.GetString() : null;
            message = string.IsNullOrWhiteSpace(msg) ? FallbackMessage(code) : msg;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
