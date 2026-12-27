using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

using MudAdmin.Api.OperLog;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Filters;

/// <summary>
/// 操作日志结果级成败判定：在结果写出前识别 R 信封非 200 与模型校验失败并写入失败标记。
/// 必须实现 IAlwaysRunResultFilter：授权过滤器短路、模型校验短路时普通结果过滤器不保证执行。
/// 只读取结果并写标记，不修改响应体形态。
/// </summary>
public sealed class OperLogOutcomeResultFilter : IAlwaysRunResultFilter
{
    private const int MaxValidationErrors = 3;

    public void OnResultExecuting(ResultExecutingContext context)
    {
        var value = context.Result switch
        {
            ObjectResult { Value: not null } objectResult => objectResult.Value,
            JsonResult { Value: not null } jsonResult => jsonResult.Value,
            _ => null
        };

        switch (value)
        {
            case IResultEnvelope envelope:
                if (envelope.Code != HttpStatus.Success)
                {
                    OperLogOutcome.MarkFailure(context.HttpContext,
                        string.IsNullOrWhiteSpace(envelope.Msg) ? null : envelope.Msg);
                }
                break;
            case ValidationProblemDetails problem:
                OperLogOutcome.MarkFailure(context.HttpContext, SummarizeValidation(problem.Errors));
                break;
            case SerializableError error:
                OperLogOutcome.MarkFailure(context.HttpContext, SummarizeSerializableError(error));
                break;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    private static string SummarizeValidation(IDictionary<string, string[]>? errors)
    {
        var messages = errors?.Values
            .SelectMany(static values => values)
            .Where(static message => !string.IsNullOrWhiteSpace(message))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxValidationErrors)
            .ToArray();

        return messages is { Length: > 0 }
            ? string.Join("；", messages)
            : OperLogOutcome.FallbackMessage(HttpStatus.BadRequest);
    }

    private static string SummarizeSerializableError(IDictionary<string, object?> errors)
    {
        var messages = new List<string>();
        foreach (var value in errors.Values)
        {
            switch (value)
            {
                case string text when !string.IsNullOrWhiteSpace(text):
                    messages.Add(text);
                    break;
                case IEnumerable<string> values:
                    messages.AddRange(values.Where(static item => !string.IsNullOrWhiteSpace(item)));
                    break;
            }

            if (messages.Count >= MaxValidationErrors)
            {
                break;
            }
        }

        var distinct = messages.Distinct(StringComparer.Ordinal).Take(MaxValidationErrors).ToArray();
        return distinct.Length > 0
            ? string.Join("；", distinct)
            : OperLogOutcome.FallbackMessage(HttpStatus.BadRequest);
    }
}
