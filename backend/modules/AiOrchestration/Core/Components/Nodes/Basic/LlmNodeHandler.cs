using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

    /// <summary>
/// LLM 节点：单次模型调用，走节点端口复用既有模型目录与降级链；
/// 配额按端口三段式预扣/结算/归还，输出统一脱敏。
/// </summary>
public sealed class LlmNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Llm;

    private const int MaxStructuredFixAttempts = 2;

    private const int ErrorSampleLength = 500;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
    {
        var node = context.Node;
        var ports = context.Run.Ports;
        var modelKey = node.StringParam("modelKey")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed, "LLM 节点缺少 modelKey");

        var systemInstruction = await context.RenderAsync(node.StringParam("systemInstruction"), ct)
            .ConfigureAwait(false);
        var userText = await context.RenderAsync(node.StringParam("userTemplate") ?? context.Query, ct)
            .ConfigureAwait(false);

        var messages = context.BuildHistory(node.IntParam("historyWindow") ?? 0);
        var chat = new List<AiNodeChatMessage>(messages.Count + 1)
        {
            new("user", userText, AiNodeParams.BoolParam(node, "visualAttachments") == true
                ? context.Attachments
                : null),
        };

                var parameters = AiNodeModelParameters.Read(node);
        var maxOutputTokens = node.IntParam("maxOutputTokens") ?? 0;
        var structured = AiNodeParams.ObjectJsonParam(node, "structuredOutput");

        var estimated = AiNodeExecutionContext.EstimateInputTokens(
            systemInstruction.Length + userText.Length + messages.Sum(static message => message.Content.Length));
        var lease = await ports.Quota.ReserveAsync(new AiNodeQuotaRequest(context.Call, modelKey,
            estimated, Math.Max(1, maxOutputTokens)), ct).ConfigureAwait(false);
        if (lease is null)
        {
            throw new AiWorkflowExecutionException(AiChatErrorCodes.QuotaExceeded, $"模型 {modelKey} 配额不足");
        }

        var modelRequest = new AiNodeModelRequest(context.Call, modelKey,
            systemInstruction, chat, parameters,
            string.IsNullOrWhiteSpace(structured) ? null : new AiNodeStructuredOutput(structured),
            Math.Max(1, maxOutputTokens));

        try
        {
            // 结构化输出节点不参与延迟流式：契约要求收束后解析校验
            if (context.AllowStreaming && string.IsNullOrWhiteSpace(structured))
            {
                return await AiNodeStreamPump.PumpAsync(context, ports, lease, modelKey, estimated,
                    ports.Model.OpenStreamAsync(modelRequest, ct), ct).ConfigureAwait(false);
            }

            var attemptMessages = new List<AiNodeChatMessage>(chat);
            var inputTokens = 0;
            var outputTokens = 0;
            for (var attempt = 0; ; attempt++)
            {
                var result = await ports.Model.InvokeAsync(modelRequest with { Messages = attemptMessages }, ct)
                    .ConfigureAwait(false);
                inputTokens += Math.Max(0, result.InputTokens);
                outputTokens += Math.Max(0, result.OutputTokens);

                var content = result.Content;
                if (!string.IsNullOrWhiteSpace(structured))
                {
                    if (!TryNormalizeStructured(result.Content, structured, out var normalized, out var issue))
                    {
                        if (attempt >= MaxStructuredFixAttempts)
                        {
                            throw new AiWorkflowExecutionException(
                                AiOrchestrationRunCodes.StructuredOutputInvalid,
                                $"结构化输出经 {MaxStructuredFixAttempts} 次修复重试仍不符合 schema：{issue}；末次输出：{Sample(result.Content)}");
                        }

                        attemptMessages.Add(new AiNodeChatMessage("assistant", result.Content));
                        attemptMessages.Add(new AiNodeChatMessage("user",
                            $"上一次输出不符合结构化 schema：{issue}。请只返回符合 schema 的 JSON，不要附加解释文本。"));
                        continue;
                    }

                    content = normalized;
                }

                await ports.Quota.CommitAsync(lease, outputTokens, ct).ConfigureAwait(false);
                return new AiNodeExecutionData(content, result.ModelKey, inputTokens, outputTokens,
                    BudgetExceeded: result.BudgetExceeded);
            }
        }
        catch
        {
            await ports.Quota.ReleaseAsync(lease, ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>剥离 Markdown 代码围栏，供结构化输出解析使用。</summary>
    private static string StripCodeFence(string content)
    {
        var text = content?.Trim() ?? string.Empty;
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstNewline = text.IndexOf('\n');
        var closing = text.LastIndexOf("```", StringComparison.Ordinal);
        return firstNewline >= 0 && closing > firstNewline ? text[(firstNewline + 1)..closing].Trim() : text;
    }

    /// <summary>
    /// 结构化输出归一化：解析 JSON、按需解包框架对非对象 schema 的单属性包装，再按 schema 子集校验。
    /// </summary>
    private static bool TryNormalizeStructured(string content, string schemaJson,
        out string normalized, out string issue)
    {
        normalized = string.Empty;
        issue = string.Empty;
        JsonElement candidate;
        try
        {
            using var document = JsonDocument.Parse(StripCodeFence(content));
            candidate = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            issue = "输出不是合法 JSON";
            return false;
        }

        try
        {
            var schema = AiNodeComponentRegistry.ParseSchema(schemaJson);
            // MAF 对非对象 schema 会以单属性对象包装结果；按同一口径解包后再校验
            if (candidate.ValueKind == JsonValueKind.Object && !ExpectsObjectRoot(schema))
            {
                var wrapped = candidate.EnumerateObject().ToArray();
                if (wrapped.Length == 1)
                {
                    candidate = wrapped[0].Value.Clone();
                }
            }

            var validation = AiNodeParamSchema.Validate(schema, candidate);
            if (validation.Count > 0)
            {
                issue = string.Join("；", validation.Select(static item => item.Message));
                return false;
            }
        }
        catch (JsonException ex)
        {
            issue = $"schema 无法解析：{ex.Message}";
            return false;
        }

        normalized = candidate.GetRawText();
        return true;
    }

    /// <summary>schema 未显式声明根类型为非 object 时按 object 期望处理（宽松关键字）。</summary>
    private static bool ExpectsObjectRoot(JsonElement schema)
        => !schema.TryGetProperty("type", out var type)
           || type.ValueKind != JsonValueKind.String
           || string.Equals(type.GetString(), "object", StringComparison.Ordinal);

    private static string Sample(string content)
        => content.Length <= ErrorSampleLength ? content : content[..ErrorSampleLength] + "…";

}
