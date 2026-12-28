using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.OperLog;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 操作日志中间件
/// 仅对标注 <see cref="OperLogAttribute"/> 的端点生效；记录请求参数（请求体或查询串，脱敏、截断）、响应结果（限量旁路）、
/// 状态/异常/耗时，并在响应完成后把 <see cref="OperLogEvent"/> 投入后台队列，由消费者异步落库。
/// 日志失败绝不影响业务响应（全链路兜底；入队非阻塞，落库在后台独立作用域完成）。
/// <para>
/// 采集面规则：Action 级标注优先；类级标注只覆盖写操作，GET/HEAD/OPTIONS 查询不产生操作日志
/// （源端仅对写接口标注 @Log；类级特性会被 MVC 合并进 endpoint metadata，因此必须显式反射区分来源）。
/// </para>
/// </summary>
public sealed partial class OperLogMiddleware(RequestDelegate next, ILogger<OperLogMiddleware> logger)
{
    /// <summary>列宽兜底上限（字符）：sys_oper_log.oper_param / json_result / error_msg 均为 2000</summary>
    private const int MaxColumnChars = 2000;

    /// <summary>响应体旁路缓冲上限（字节）：超出后整体放弃采集（不落半截正文）</summary>
    private const int MaxResponseBufferBytes = 8192;

    /// <summary>
    /// 采集请求体上限（字节）：MaxParamChars 最大 2000 字符，UTF-8 单字符最多 4 字节，
    /// 16 KB 保证 2000 个四字节字符（含 JSON 包装）不被中途截断而撕裂多字节序列。
    /// </summary>
    private const int MaxRequestBufferBytes = 16 * 1024;

    private static readonly ConcurrentDictionary<MethodInfo, OperLogAttribute?> ActionAttributeCache = new();
    private static readonly ConcurrentDictionary<Type, OperLogAttribute?> ControllerAttributeCache = new();

    public async Task InvokeAsync(HttpContext context, ICurrentUser currentUser, IClientInfo clientInfo,
        IOperLogDispatcher queue, TimeProvider timeProvider, IOptions<OperLogOptions> options)
    {
        var attribute = ResolveAttribute(context);
        if (attribute is null)
        {
            await next(context);
            return;
        }

        // 查询记录开关（Logs:OperLog:RecordQueries，默认 false）：只读查询不进入采集与发布链路，
        // 既省掉响应体旁路缓冲，也避免页面刷新把审计表写成访问流水。
        if (!options.Value.RecordQueries && IsQueryRequest(context, attribute))
        {
            OperLogMetrics.OnSkipped("query-disabled");
            await next(context);
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var requestParam = attribute.IsSaveRequestData ? await ReadRequestBodyAsync(context) : null;
        if (attribute.IsSaveRequestData && string.IsNullOrEmpty(requestParam))
        {
            requestParam = ReadQueryString(context);
        }
        requestParam = ExcludeParams(context, requestParam, attribute.ExcludeParamNames);

        var originalBody = context.Response.Body;
        using var capture = new LimitCaptureStream(originalBody, MaxResponseBufferBytes);
        context.Response.Body = capture;

        string? errorMsg = null;
        var status = 0;
        try
        {
            await next(context);
            // 成败判定统一走 OperLogOutcome：显式标记 → 响应信封 → HTTP 状态码 → 成功
            var capturedForOutcome = capture.Overflowed ? null : capture.GetCapturedText();
            (status, errorMsg) = OperLogOutcome.Resolve(context, context.Response.StatusCode, capturedForOutcome);
        }
        catch (Exception ex)
        {
            status = 1;
            // 下游标记（如客户端中断）已写入 Items 时优先采用，避免异常兜底覆盖具体原因
            errorMsg = context.Items.TryGetValue(OperLogConstants.ErrorItemKey, out var item)
                && item is string message
                && !string.IsNullOrWhiteSpace(message)
                    ? message
                    : ex is OperationCanceledException && context.RequestAborted.IsCancellationRequested
                        ? OperLogOutcome.ClientAbortMessage
                        : string.IsNullOrWhiteSpace(ex.Message)
                            ? OperLogOutcome.FallbackMessage(HttpStatus.Error)
                            : ex.Message;
            throw;
        }
        finally
        {
            stopwatch.Stop();
            context.Response.Body = originalBody;
            // 响应已写完：把采集结果投入后台队列即返回，落库在独立作用域异步完成，不再阻塞本次请求的完成时延。
            Dispatch(context, attribute, requestParam, capture, status, errorMsg, stopwatch.ElapsedMilliseconds,
                currentUser, clientInfo, queue, timeProvider, options.Value);
        }
    }

    private void Dispatch(HttpContext context, OperLogAttribute attribute, string? requestParam,
        LimitCaptureStream capture, int status, string? errorMsg, long costTime, ICurrentUser currentUser,
        IClientInfo clientInfo, IOperLogDispatcher queue, TimeProvider timeProvider, OperLogOptions options)
    {
        try
        {
            // 认证事件（OnTokenValidated）已把 LoginUser 交接在 Items；中间件位于认证之前，Items 是主来源。
            // 直接 new 中间件的单测/特殊端点无 Items 时回退注入的 ICurrentUser。
            var loginUser = context.Items[TokenConstants.LoginUserKey] as LoginUser ?? currentUser.LoginUser;
            var responseBody = CaptureResponse(context, attribute, capture, options);
            if (status == 1 && string.IsNullOrWhiteSpace(errorMsg))
            {
                errorMsg = OperLogOutcome.FallbackMessage(HttpStatus.Error);
            }

            var endpoint = context.GetEndpoint();
            var action = (endpoint as RouteEndpoint)?.Metadata.GetMetadata<ControllerActionDescriptor>();
            var method = action is null ? null : $"{action.MethodInfo.DeclaringType?.FullName}.{action.ActionName}";

            var businessType = attribute.BusinessType ?? InferBusinessType(context);
            if (attribute.BusinessType is null)
            {
                OperLogMetrics.OnInferred();
            }

            // 夹逼到 [1, 列宽]：配置为 0/负数时不至于把参数与响应体整体清空
            var maxParamChars = Math.Clamp(options.MaxParamChars, 1, MaxColumnChars);
            var maxResultChars = Math.Clamp(
                status == 1 ? options.MaxFailureResultChars : options.MaxResultChars, 1, MaxColumnChars);

            if (context.Items.ContainsKey(SensitiveTermMiddleware.RequestRejectedItemKey))
            {
                requestParam = null;
            }

            var evt = new OperLogEvent(
                attribute.Title,
                (int)businessType,
                LogFieldTruncator.Truncate(method, 200),
                context.Request.Method,
                ResolveOperatorType(loginUser),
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
                MaskAndTruncate(requestParam, maxParamChars, options.SensitiveFields),
                MaskAndTruncate(responseBody, maxResultChars, options.SensitiveFields),
                status,
                LogFieldTruncator.Truncate(errorMsg, MaxColumnChars),
                timeProvider.GetUtcNow().UtcDateTime,
                costTime,
                LogFieldTruncator.Truncate(attribute.Action ?? DefaultActionLabel(businessType), 50),
                LogFieldTruncator.Truncate(attribute.Target, 50),
                LogFieldTruncator.Truncate(ResolveTargetId(context, attribute.TargetRouteKey), 128),
                Activity.Current?.TraceId.ToString());

            // 入队即返回；落库由后台服务在独立作用域完成。队列满时丢弃并计入 skipped 指标（日志是旁路能力）。
            if (!queue.TryEnqueue(evt))
            {
                OperLogMetrics.OnSkipped("queue-full");
                Log.LogWarning3(logger, context.Request.Path);
            }
        }
        catch (Exception ex)
        {
            OperLogMetrics.OnPublishedFailed();
            Log.LogWarning1(logger, ex, context.Request.Path);
        }
    }

    /// <summary>操作类别：未登录 0，后台（pc/未知设备）1，手机端（app/xcx）2</summary>
    private static int ResolveOperatorType(LoginUser? loginUser)
    {
        if (loginUser is null)
        {
            return 0;
        }

        return loginUser.DeviceType is "app" or "xcx" ? 2 : 1;
    }

    /// <summary>
    /// 响应体采集：端点开关 + 全局开关 + 内容类型三重判定；二进制（Excel/附件/图片）不采集，
    /// 避免按 UTF-8 解码后把乱码写进 json_result。
    /// </summary>
    private static string? CaptureResponse(HttpContext context, OperLogAttribute attribute, LimitCaptureStream capture,
        OperLogOptions options)
    {
        if (!attribute.IsSaveResponseData)
        {
            return null;
        }

        if (!options.CaptureResponse)
        {
            OperLogMetrics.OnSkipped("response-capture-disabled");
            return null;
        }

        if (!IsTextContent(context.Response.ContentType))
        {
            OperLogMetrics.OnSkipped("non-text-response");
            return null;
        }

        // 超过缓冲上限的响应只保留半截，按 UTF-8 解码还可能撕裂多字节字符，
        // 写库得到的不是有效 JSON，反而污染排查线索；直接放弃采集并计入指标。
        if (capture.Overflowed)
        {
            OperLogMetrics.OnSkipped("response-too-large");
            return null;
        }

        return capture.GetCapturedText();
    }

    /// <summary>可采集的文本响应类型（JSON/XML/text；不含 Excel/附件/图片等二进制）</summary>
    private static bool IsTextContent(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        return contentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase)
               || contentType.StartsWith("application/xml", StringComparison.OrdinalIgnoreCase)
               || contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
               || contentType.Contains("+json", StringComparison.OrdinalIgnoreCase)
               || contentType.Contains("+xml", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>只读查询判定：显式 <see cref="BusinessType.Query"/>，或未声明业务类型时的 GET/HEAD/OPTIONS 兜底</summary>
    private static bool IsQueryRequest(HttpContext context, OperLogAttribute attribute)
    {
        if (attribute.BusinessType == BusinessType.Query)
        {
            return true;
        }

        if (attribute.BusinessType is not null)
        {
            return false;
        }

        var method = context.Request.Method;
        return HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
    }

    /// <summary>
    /// 业务类型推导（兜底路径：写操作未显式声明时按路由末段与方法推断，并计入 inferred 指标）。
    /// /export → 导出；/importData|/importTemplate|/import → 导入；/clean → 清空；/authRole → 授权；
    /// 其余 POST → 新增、PUT/PATCH → 修改、DELETE → 删除，GET/HEAD/OPTIONS → 查询。
    /// </summary>
    private static BusinessType InferBusinessType(HttpContext context)
    {
        var segments = context.Request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (segments.Length > 0)
        {
            var last = segments[^1];
            if (last.Equals("export", StringComparison.OrdinalIgnoreCase))
            {
                return BusinessType.Export;
            }

            if (last.Equals("clean", StringComparison.OrdinalIgnoreCase))
            {
                return BusinessType.Clean;
            }

            if (segments.Any(static s => s.Equals("import", StringComparison.OrdinalIgnoreCase))
                || last.Equals("importData", StringComparison.OrdinalIgnoreCase)
                || last.Equals("importTemplate", StringComparison.OrdinalIgnoreCase))
            {
                return BusinessType.Import;
            }

            if (segments.Any(static s => s.Equals("authRole", StringComparison.OrdinalIgnoreCase)))
            {
                return BusinessType.Grant;
            }
        }

        return context.Request.Method switch
        {
            "POST" => BusinessType.Insert,
            "PUT" or "PATCH" => BusinessType.Update,
            "DELETE" => BusinessType.Delete,
            _ => BusinessType.Query
        };
    }

    /// <summary>未声明 Action 时回填业务类型标签，保证列表"操作"列不空</summary>
    private static string DefaultActionLabel(BusinessType businessType) => businessType switch
    {
        BusinessType.Insert => "新增",
        BusinessType.Update => "修改",
        BusinessType.Delete => "删除",
        BusinessType.Grant => "授权",
        BusinessType.Export => "导出",
        BusinessType.Import => "导入",
        BusinessType.Force => "强退",
        BusinessType.GenCode => "生成代码",
        BusinessType.Clean => "清空数据",
        BusinessType.Query => "查询",
        _ => "其它"
    };

    /// <summary>
    /// 目标对象标识：优先显式 TargetRouteKey，否则按 id → ids → *Id 探测路由值。
    /// 取不到（如批量导入无路由参数）返回 null，前端展示为 "-"。
    /// </summary>
    private static string? ResolveTargetId(HttpContext context, string? targetRouteKey)
    {
        var values = context.Request.RouteValues;

        if (!string.IsNullOrWhiteSpace(targetRouteKey))
        {
            if (values.TryGetValue(targetRouteKey, out var explicitValue) && explicitValue is not null)
            {
                return explicitValue.ToString();
            }

            // 源端部分接口把对象 ID 放在 query（如 /system/user/authRole?userId=）
            return context.Request.Query.TryGetValue(targetRouteKey, out var queryValue) && queryValue.Count > 0
                ? queryValue.ToString()
                : null;
        }

        if (values.Count == 0)
        {
            return null;
        }

        if (values.TryGetValue("id", out var id) && id is not null)
        {
            return id.ToString();
        }

        if (values.TryGetValue("ids", out var ids) && ids is not null)
        {
            return ids.ToString();
        }

        foreach (var (key, value) in values)
        {
            if (value is not null && key.EndsWith("Id", StringComparison.OrdinalIgnoreCase))
            {
                return value.ToString();
            }
        }

        return null;
    }

    /// <summary>
    /// 取 Action 级标注，缺省回退到 Controller 级标注（仅写操作）。
    /// 注意：不能使用 <c>EndpointMetadata.GetMetadata&lt;OperLogAttribute&gt;</c>——MVC 构建
    /// EndpointMetadata 时已把控制器类特性合并进每个 Action，无法区分来源，会让 GET 也被记录。
    /// </summary>
    private static OperLogAttribute? ResolveAttribute(HttpContext context)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata is null)
        {
            return null;
        }

        // 非 MVC 端点（MCP 等）：保持原有 metadata 语义
        if (metadata.GetMetadata<ControllerActionDescriptor>() is not { } descriptor)
        {
            return metadata.GetMetadata<OperLogAttribute>();
        }

        // 1) Action 显式标注优先：同时决定"是否记录"和"业务类型"
        var actionLevel = ActionAttributeCache.GetOrAdd(descriptor.MethodInfo, static methodInfo =>
            methodInfo.GetCustomAttributes(typeof(OperLogAttribute), true).OfType<OperLogAttribute>().FirstOrDefault());
        if (actionLevel is not null)
        {
            return actionLevel;
        }

        // 2) 类级标注只对写操作生效：查询请求不产生操作日志
        var controllerLevel = ControllerAttributeCache.GetOrAdd(descriptor.ControllerTypeInfo.AsType(),
            static controllerType => controllerType.GetCustomAttributes(typeof(OperLogAttribute), true)
                .OfType<OperLogAttribute>().FirstOrDefault());
        if (controllerLevel is null)
        {
            return null;
        }

        var method = context.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        {
            OperLogMetrics.OnSkipped("query");
            return null;
        }

        return controllerLevel;
    }

    /// <summary>查询串采集（GET 参数不在请求体中），保留原始 <c>?k=v&amp;k2=v2</c> 形态交由脱敏与截断处理</summary>
    private static string? ReadQueryString(HttpContext context)
        => context.Request.QueryString.HasValue ? context.Request.QueryString.Value : null;

    /// <summary>
    /// 读取请求体（有界采集前 8192 字节，读满即止；chunked 无 ContentLength 同样采集；
    /// multipart 跳过；必须开启缓冲后重置位置供 MVC 重读）。GET/HEAD/OPTIONS 无业务请求体，
    /// 直接走查询串采集，避免为空体分配 16 KB 缓冲。
    /// </summary>
    private static async Task<string?> ReadRequestBodyAsync(HttpContext context)
    {
        try
        {
            if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)
                || HttpMethods.IsOptions(context.Request.Method))
            {
                return null;
            }

            if (context.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) == true
                || context.Request.ContentLength is 0)
            {
                return null;
            }

            context.Request.EnableBuffering(MaxRequestBufferBytes);
            var capacity = context.Request.ContentLength is > 0
                ? (int)Math.Min(context.Request.ContentLength.Value, MaxRequestBufferBytes)
                : 4096;
            var buffer = ArrayPool<byte>.Shared.Rent(capacity);
            try
            {
                var total = 0;
                while (total < MaxRequestBufferBytes)
                {
                    if (total == buffer.Length)
                    {
                        var grown = ArrayPool<byte>.Shared.Rent(Math.Min(MaxRequestBufferBytes, buffer.Length * 2));
                        buffer.AsSpan(0, total).CopyTo(grown);
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = grown;
                    }

                    var read = await context.Request.Body.ReadAsync(
                        buffer.AsMemory(total, Math.Min(buffer.Length, MaxRequestBufferBytes) - total),
                        context.RequestAborted);
                    if (read == 0)
                    {
                        break;
                    }

                    total += read;
                }

                return total == 0 ? null : Encoding.UTF8.GetString(buffer, 0, total);
            }
            finally
            {
                if (context.Request.Body.CanSeek)
                {
                    context.Request.Body.Position = 0;
                }

                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// ExcludeParamNames 落地：仅对完整 JSON 对象移除命中属性；解析失败或截断时放弃采集，避免敏感字段泄漏。
    /// 非 JSON（表单等）不做属性排除，继续由敏感字段掩码处理。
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
                return null;
            }

            var excludedNames = excludeParamNames.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var matchingKeys = obj.Where(pair => excludedNames.Contains(pair.Key)).Select(pair => pair.Key).ToArray();
            foreach (var key in matchingKeys)
            {
                obj.Remove(key);
            }
            return matchingKeys.Length > 0 ? obj.ToJsonString() : body;
        }
        catch (JsonException ex)
        {
            Log.LogWarning2(logger, ex, context.Request.Path);
            return null;
        }
    }

    /// <summary>集中脱敏（敏感字段清单）后按上限截断（掩码替换后再计长）</summary>
    private static string? MaskAndTruncate(string? text, int max, IReadOnlyList<string> sensitiveFields)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        return LogFieldTruncator.Truncate(SensitiveFieldMasker.Mask(text, sensitiveFields), max);
    }

    /// <summary>
    /// 响应旁路流：超过上限后停止采集但仍透传给客户端（避免大文件/导出占用内存）。
    /// </summary>
    private sealed class LimitCaptureStream(Stream inner, int limit) : Stream
    {
        private byte[]? _capture;
        private int _length;
        private bool _overflow;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }

        /// <summary>是否已超出采集缓冲上限（超出后正文不完整，不应落库）</summary>
        public bool Overflowed => _overflow;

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
            => _length == 0 ? null : Encoding.UTF8.GetString(_capture!, 0, _length);

        private void Capture(ReadOnlySpan<byte> span)
        {
            if (_overflow)
            {
                return;
            }

            var required = _length + span.Length;
            if (required > limit)
            {
                _overflow = true;
                return;
            }

            if (_capture is null)
            {
                _capture = ArrayPool<byte>.Shared.Rent(Math.Max(256, required));
            }
            else if (required > _capture.Length)
            {
                var grown = ArrayPool<byte>.Shared.Rent(Math.Min(limit, Math.Max(required, _capture.Length * 2)));
                _capture.AsSpan(0, _length).CopyTo(grown);
                ArrayPool<byte>.Shared.Return(_capture);
                _capture = grown;
            }

            span.CopyTo(_capture.AsSpan(_length));
            _length = required;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _capture is not null)
            {
                ArrayPool<byte>.Shared.Return(_capture);
                _capture = null;
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "操作日志采集失败：{Path}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, Microsoft.AspNetCore.Http.PathString path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "请求参数排除解析失败，已放弃采集：{Path}")]
        public static partial void LogWarning2(ILogger logger, JsonException exception, Microsoft.AspNetCore.Http.PathString path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "操作日志队列已满，丢弃一条日志：{Path}")]
        public static partial void LogWarning3(ILogger logger, Microsoft.AspNetCore.Http.PathString path);

    }
}
