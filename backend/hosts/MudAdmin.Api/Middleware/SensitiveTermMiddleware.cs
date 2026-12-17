using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Push;
using MudAdmin.Api.Serialization.SensitiveTerms;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 业务敏感词脱敏中间件（双向）：
/// 1) 输出：非豁免用户看到的 JSON 字符串值中，生效规则的术语替换为别名；
/// 2) 输入：别名还原为真实文本（含已停用规则的别名历史），查询串/表单/JSON 均覆盖；
/// 3) 写守卫：非豁免用户提交生效中的真实术语直接拒绝（先于还原，防止绕过）。
/// 位于 OperLog 内侧：日志记录到的是已脱敏响应；位于 ApiCrypto/响应压缩内侧：改写先于加密与压缩。
/// </summary>
public sealed class SensitiveTermMiddleware(
    RequestDelegate next,
    SensitiveTermMatcherSelector selector,
    SensitiveTermRequestRewriter requestRewriter,
    SensitiveTermResponseRewriter responseRewriter)
{
    internal const string RequestRejectedItemKey = "SensitiveTerm.RequestRejected";

    public async Task InvokeAsync(HttpContext context, ISensitiveTermRuleSetProvider ruleSetProvider)
    {
        if (ShouldSkip(context.Request.Path)
            || context.GetEndpoint()?.Metadata.GetMetadata<SseEndpointAttribute>() is not null)
        {
            await next(context);
            return;
        }

        var ruleSet = await ruleSetProvider.GetAsync(context.RequestAborted);
        if (ruleSet.IsEmpty)
        {
            await next(context);
            return;
        }

        var selection = selector.Select(ruleSet, CurrentUserAmbient.Current);
        if (selection.Bypass)
        {
            await next(context);
            return;
        }

        if (selection.Output.IsEmpty && selection.Restore.IsEmpty)
        {
            await next(context);
            return;
        }

        if (!selection.Restore.IsEmpty
            && await requestRewriter.RewriteAsync(context, selection.Restore, selection.Guard, context.RequestAborted))
        {
            return;
        }

        if (selection.Output.IsEmpty)
        {
            await next(context);
            return;
        }

        await responseRewriter.InvokeAsync(context, selection.Output, next, context.RequestAborted);
    }

    private static bool ShouldSkip(PathString path)
    {
        var value = path.Value.AsSpan();
        var segmentIndex = 0;
        var previousWasSystem = false;
        while (!value.IsEmpty)
        {
            while (!value.IsEmpty && value[0] == '/')
            {
                value = value[1..];
            }

            if (value.IsEmpty)
            {
                break;
            }

            var separator = value.IndexOf('/');
            var segment = separator < 0 ? value : value[..separator];
            if ((segmentIndex == 0 && IsSkippedRootSegment(segment))
                || (segmentIndex == 1 && previousWasSystem
                    && segment.Equals("sensitive-term", StringComparison.OrdinalIgnoreCase))
                || IsSkippedSegment(segment))
            {
                return true;
            }

            previousWasSystem = segment.Equals("system", StringComparison.OrdinalIgnoreCase);
            segmentIndex++;
            value = separator < 0 ? default : value[(separator + 1)..];
        }

        return false;
    }

    private static bool IsSkippedRootSegment(ReadOnlySpan<char> segment)
        => segment.Equals("auth", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("install", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("mcp", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("openapi", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("scalar", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("health", StringComparison.OrdinalIgnoreCase);

    private static bool IsSkippedSegment(ReadOnlySpan<char> segment)
        => segment.Equals("export", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("exportPdf", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("download", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("template", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("importTemplate", StringComparison.OrdinalIgnoreCase)
           || segment.Equals("sse", StringComparison.OrdinalIgnoreCase);
}
