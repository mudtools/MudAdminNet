using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Mvc.Controllers;

using RuoYi.Api.Contracts.Events;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Log;

namespace RuoYi.Api.Middleware;

/// <summary>
/// 操作日志中间件（对应源 @Log + LogAspect）：
/// 仅对标注 <see cref="OperLogAttribute"/> 的端点生效；记录请求参数（脱敏、截断）、响应结果（限量旁路）、
/// 状态/异常/耗时，并在响应完成后发布 <see cref="OperLogEvent"/> 由消费者异步落库。
/// 日志失败绝不影响业务响应（全链路兜底）。
/// </summary>
public sealed partial class OperLogMiddleware(RequestDelegate next, ILogger<OperLogMiddleware> logger)
{
    /// <summary>请求/响应体采集上限（字符），避免大报文放大日志表</summary>
    private const int MaxBodyChars = 2000;

    /// <summary>响应体缓冲上限（字节），超出部分直通不记录</summary>
    private const int MaxResponseBufferBytes = 8192;

    /// <summary>采集请求体上限（字节）</summary>
    private const int MaxRequestBufferBytes = 8192;

    public async Task InvokeAsync(HttpContext context, ICurrentUser currentUser, IClientInfo clientInfo,
        IPublisher publisher, TimeProvider timeProvider)
    {
        var attribute = ResolveAttribute(context);
        if (attribute is null)
        {
            await next(context);
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var requestParam = attribute.IsSaveRequestData ? await ReadRequestBodyAsync(context) : null;
        requestParam = ExcludeParams(context, requestParam, attribute.ExcludeParamNames);

        var originalBody = context.Response.Body;
        using var capture = new LimitCaptureStream(originalBody, MaxResponseBufferBytes);
        context.Response.Body = capture;

        string? errorMsg = null;
        var status = 0;
        try
        {
            await next(context);
            // 异常标记优先：业务异常被过滤器转 HTTP 200 + R 错误体后，状态码不再可信
            if (context.Items.TryGetValue(OperLogConstants.ErrorItemKey, out var marked) && marked is string mark)
            {
                status = 1;
                errorMsg = mark;
            }
            else
            {
                status = context.Response.StatusCode >= 400 ? 1 : 0;
            }
        }
        catch (Exception ex)
        {
            status = 1;
            errorMsg = ex.Message;
            throw;
        }
        finally
        {
            stopwatch.Stop();
            context.Response.Body = originalBody;
            await PublishAsync(context, attribute, requestParam, capture, status, errorMsg, stopwatch.ElapsedMilliseconds,
                currentUser, clientInfo, publisher, timeProvider);
        }
    }

    private async Task PublishAsync(HttpContext context, OperLogAttribute attribute, string? requestParam,
        LimitCaptureStream capture, int status, string? errorMsg, long costTime, ICurrentUser currentUser,
        IClientInfo clientInfo, IPublisher publisher, TimeProvider timeProvider)
    {
        try
        {
            var loginUser = currentUser.LoginUser;
            var responseBody = attribute.IsSaveResponseData ? capture.GetCapturedText() : null;
            var endpoint = context.GetEndpoint();
            var action = (endpoint as RouteEndpoint)?.Metadata.GetMetadata<ControllerActionDescriptor>();
            var method = action is null ? null : $"{action.MethodInfo.DeclaringType?.FullName}.{action.ActionName}";

            var evt = new OperLogEvent(
                attribute.Title,
                (int)(attribute.BusinessType ?? InferBusinessType(context)),
                LogFieldTruncator.Truncate(method, 200),
                context.Request.Method,
                loginUser is null ? 0 : 1,
                loginUser?.Username,
                loginUser?.UserId,
                loginUser?.DeptId,
                loginUser?.DeptName,
                loginUser?.ClientKey,
                loginUser?.DeviceType,
                clientInfo.Browser,
                clientInfo.Os,
                LogFieldTruncator.Truncate(context.Request.Path.Value, 255),
                clientInfo.Ip,
                loginUser?.LoginLocation,
                MaskAndTruncate(requestParam, MaxBodyChars),
                MaskAndTruncate(responseBody, MaxBodyChars),
                status,
                LogFieldTruncator.Truncate(errorMsg, MaxBodyChars),
                timeProvider.GetUtcNow().UtcDateTime,
                costTime);

            // 响应已完成，使用独立取消令牌保证日志不因客户端断开而丢失
            await publisher.Publish(evt, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogWarning1(logger, ex, context.Request.Path);
        }
    }

    /// <summary>
    /// 业务类型推导（源端为逐 Action 标注，这里按路由与方法等价推断）：
    /// /export → 导出；/importData|/importTemplate → 导入；/clean → 清空；/authRole → 授权；/unlock → 其它；
    /// 其余 POST → 新增、PUT → 修改、DELETE → 删除。
    /// </summary>
    private static BusinessType InferBusinessType(HttpContext context)
    {
        var path = context.Request.Path.Value?.ToLowerInvariant() ?? string.Empty;
        if (path.EndsWith("/export", StringComparison.Ordinal))
        {
            return BusinessType.Export;
        }
        if (path.Contains("/import", StringComparison.Ordinal))
        {
            return BusinessType.Import;
        }
        if (path.EndsWith("/clean", StringComparison.Ordinal))
        {
            return BusinessType.Clean;
        }
        if (path.Contains("/authrole", StringComparison.Ordinal))
        {
            return BusinessType.Grant;
        }
        if (path.Contains("/unlock", StringComparison.Ordinal))
        {
            return BusinessType.Other;
        }

        return context.Request.Method switch
        {
            "POST" => BusinessType.Insert,
            "PUT" or "PATCH" => BusinessType.Update,
            "DELETE" => BusinessType.Delete,
            _ => BusinessType.Other
        };
    }

    /// <summary>
    /// 取 Action 级标注，缺省回退到 Controller 级标注。
    /// Controller 级仅用于写操作：GET/HEAD/OPTIONS 查询不记录（源端仅对写接口标注 @Log）。
    /// </summary>
    private static OperLogAttribute? ResolveAttribute(HttpContext context)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata is null)
        {
            return null;
        }

        var actionLevel = metadata.GetMetadata<OperLogAttribute>();
        if (actionLevel is not null)
        {
            return actionLevel;
        }

        var method = context.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        {
            return null;
        }

        // Controller 级：类特性不在 endpoint metadata 中，需从控制器类型反射一次
        var descriptor = metadata.GetMetadata<ControllerActionDescriptor>();
        return descriptor?.ControllerTypeInfo.GetCustomAttributes(typeof(OperLogAttribute), true)
            .OfType<OperLogAttribute>()
            .FirstOrDefault();
    }

    /// <summary>
    /// 读取请求体（有界采集前 8192 字节，读满即止；chunked 无 ContentLength 同样采集；
    /// multipart 跳过；必须开启缓冲后重置位置供 MVC 重读）。
    /// </summary>
    private static async Task<string?> ReadRequestBodyAsync(HttpContext context)
    {
        try
        {
            if (context.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) == true
                || context.Request.ContentLength is 0)
            {
                return null;
            }

            context.Request.EnableBuffering(MaxRequestBufferBytes);
            var buffer = new byte[MaxRequestBufferBytes];
            var total = 0;
            int read;
            while (total < buffer.Length
                   && (read = await context.Request.Body.ReadAsync(buffer.AsMemory(total, buffer.Length - total))) > 0)
            {
                total += read;
            }
            context.Request.Body.Position = 0;
            return total == 0 ? null : Encoding.UTF8.GetString(buffer, 0, total);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// ExcludeParamNames 落地（源 excludeParamNames 语义）：仅对 JSON 对象请求体移除命中的顶层属性；
    /// 非 JSON（表单等）不做排除，解析失败仅记日志、按原文采集。
    /// </summary>
    private string? ExcludeParams(HttpContext context, string? body, string? excludeParamNames)
    {
        if (string.IsNullOrEmpty(body) || string.IsNullOrWhiteSpace(excludeParamNames)
            || context.Request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true)
        {
            return body;
        }

        try
        {
            if (JsonNode.Parse(body) is not JsonObject obj)
            {
                return body;
            }

            var changed = false;
            foreach (var name in excludeParamNames.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                changed |= obj.Remove(name);
            }
            return changed ? obj.ToJsonString() : body;
        }
        catch (JsonException ex)
        {
            Log.LogWarning2(logger, ex, context.Request.Path);
            return body;
        }
    }

    /// <summary>脱敏（密码类字段）后按列宽截断（掩码替换后再计长）</summary>
    private static string? MaskAndTruncate(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var masked = PasswordFieldRegex().Replace(text, "\"$1\":\"******\"");
        return LogFieldTruncator.Truncate(masked, max);
    }

    /// <summary>匹配 password/oldPassword/newPassword 等 JSON 字段值</summary>
    [GeneratedRegex("\"([a-zA-Z]*[Pp]assword)\"\\s*:\\s*\"(?:[^\"\\\\]|\\\\.)*\"")]
    private static partial Regex PasswordFieldRegex();

    /// <summary>
    /// 响应旁路流：超过上限后停止采集但仍透传给客户端（避免大文件/导出占用内存）。
    /// </summary>
    private sealed class LimitCaptureStream(Stream inner, int limit) : Stream
    {
        private readonly MemoryStream _capture = new();
        private bool _overflow;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _capture.Length;
        public override long Position { get => _capture.Position; set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Capture(buffer.AsSpan(offset, count));
            inner.Write(buffer, offset, count);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            Capture(buffer.Span);
            await inner.WriteAsync(buffer, ct);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct)
            => WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();

        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public string? GetCapturedText()
            => _capture.Length == 0 ? null : Encoding.UTF8.GetString(_capture.ToArray());

        private void Capture(ReadOnlySpan<byte> span)
        {
            if (_overflow)
            {
                return;
            }
            if (_capture.Length + span.Length > limit)
            {
                _overflow = true;
                return;
            }
            _capture.Write(span);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _capture.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "操作日志采集失败：{Path}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, Microsoft.AspNetCore.Http.PathString path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "请求参数排除解析失败，按原文采集：{Path}")]
        public static partial void LogWarning2(ILogger logger, JsonException exception, Microsoft.AspNetCore.Http.PathString path);

    }
}
