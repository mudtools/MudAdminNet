using System.Text.Json;

using Mediator;
using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 单工具直调端口：按函数名解析授权工具并用统一护栏执行；写动作产生的待确认提案随结果返回。
/// </summary>
internal sealed class AiToolInvokerAdapter(
    AiNodeToolsetBuilder toolsetBuilder,
    IMediator mediator) : IAiToolInvoker
{
    /// <inheritdoc />
    public async Task<AiToolInvokeResult> InvokeAsync(AiToolInvokeRequest request, CancellationToken ct = default)
    {
        var toolset = await toolsetBuilder.BuildAsync(request.Call,
            [new AiNodeToolSpec(request.Name)], allowWriteTools: true, autoRun: null, ct).ConfigureAwait(false);
        var tool = toolset.Tools.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, request.Name, StringComparison.Ordinal)) as AIFunction;
        if (tool is null)
        {
            throw new AiChatException(AiChatErrorCodes.UpstreamError,
                $"工具「{request.Name}」不可用或当前用户无授权");
        }

        var arguments = ParseArguments(request.ArgumentsJson);
        var result = await tool.InvokeAsync(arguments, ct).ConfigureAwait(false);
        return new AiToolInvokeResult(AsText(result), toolset.Scope.Proposals.TakePending());
    }

    /// <inheritdoc />
    public async Task<AiToolInvokeResult> ConfirmAsync(long proposalId, AiNodeCallContext nodeCall,
        CancellationToken ct = default)
    {
        // 与用户确认端点同一管线：归属校验 + Pending CAS + 执行器按 ToolKey 路由 + 失败回退重试
        var result = await mediator.Send(new ConfirmAiToolActionCommand(proposalId), ct).ConfigureAwait(false);
        var summary = string.IsNullOrEmpty(result.BillCode) ? result.Message : $"{result.Message}（单号 {result.BillCode}）";
        return new AiToolInvokeResult(summary);
    }

    /// <summary>JSON 对象参数转工具入参字典（保留原始 JSON 类型，由函数实现自行反序列化）。</summary>
    internal static AIFunctionArguments ParseArguments(string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return new AIFunctionArguments();
        }

        using var document = JsonDocument.Parse(argumentsJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new AiChatException(AiChatErrorCodes.UpstreamError, "工具入参必须是 JSON 对象");
        }

        var arguments = new AIFunctionArguments();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            arguments[property.Name] = Convert(property.Value);
        }

        return arguments;
    }

    private static object? Convert(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var integer) ? integer : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.Array => element.EnumerateArray().Select(Convert).ToList(),
        JsonValueKind.Object => element.EnumerateObject()
            .ToDictionary(static property => property.Name, static property => Convert(property.Value)),
        _ => null
    };

    private static string AsText(object? result)
    {
        if (result is null)
        {
            return "null";
        }

        if (result is string text)
        {
            return text;
        }

        if (result is JsonElement { ValueKind: JsonValueKind.String } element)
        {
            return element.GetString() ?? string.Empty;
        }

        return JsonSerializer.Serialize(result, JsonDefaults.Web);
    }
}
