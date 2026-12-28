using System.Text.Json;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Orchestration;

/// <summary>把结构化输出声明转为框架响应格式；非法 schema 退回自由文本（编译期已校验，此处仅防御）。</summary>
internal static class AiNodeStructuredOutputs
{
    public static ChatResponseFormat? ToResponseFormat(AiNodeStructuredOutput? output)
    {
        if (output is null || string.IsNullOrWhiteSpace(output.SchemaJson))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(output.SchemaJson);
            return ChatResponseFormat.ForJsonSchema(document.RootElement.Clone());
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
