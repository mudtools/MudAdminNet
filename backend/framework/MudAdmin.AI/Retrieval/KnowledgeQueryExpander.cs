using System.Diagnostics;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 知识模块查询增强（docs/需求说明-06-AI知识库.md）：供召回测试等无会话链路生成检索变体。
/// <b>指令唯一来源</b>：复用 <see cref="LlmQueryExpander.ResolveInstructionAsync"/> 与
/// <see cref="LlmQueryExpander.Parse"/>，不复制第二套 prompt，两链路扩展语义一致。
/// 模型键为空取全局默认<b>文本</b>聊天模型（预览无会话语义，不用会话模型）；未配置/不支持/失败
/// 一律返回空列表，绝不抛出（退化为单查询）。非对话链路不占对话配额（方案 D-3）：
/// 成功/零产出/失败均按检索场景落一行 <c>sys_ai_usage</c>（写失败只告警）。
/// </summary>
public sealed partial class KnowledgeQueryExpander(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    IOptions<AiRagOptions> ragOptions,
    ILoggerFactory loggerFactory,
    IAiPromptSlotProvider? slotProvider = null,
    IAiUsageRecorder? usageRecorder = null) : IAiKnowledgeQueryExpander
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<KnowledgeQueryExpander>();

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ExpandAsync(string question, string? modelKey, long userId = 0,
        int maxVariants = 0, CancellationToken ct = default)
    {
        var query = question?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            return [];
        }

        var rag = ragOptions.Value;
        if (!rag.QueryExpandEnabled)
        {
            return [];
        }

        var model = await ResolveModelAsync(modelKey, ct);
        if (model is null)
        {
            return [];
        }

        var variants = Math.Clamp(maxVariants > 0 ? maxVariants : rag.QueryExpandMaxVariants, 1, 10);

        // 非对话链路不占对话配额：失败仅按行落账，不预扣、不归还
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(rag.QueryExpandTimeoutSeconds, 1, 60)));

            var instruction = await LlmQueryExpander.ResolveInstructionAsync(slotProvider, ct);
            var agent = new ChatClientAgent(clientProvider.GetClient(model), new ChatClientAgentOptions
            {
                Name = "mudadmin-knowledge-query-expander",
                ChatOptions = new ChatOptions { Instructions = instruction }
            }, loggerFactory);
            var session = await agent.CreateSessionAsync(timeout.Token);
            var response = await agent.RunAsync(
                [new ChatMessage(ChatRole.User, $"<用户问题>\n{query}\n</用户问题>\n\n请输出 {variants} 条。")],
                session, cancellationToken: timeout.Token);

            var parsed = LlmQueryExpander.Parse(response.Text, query, variants);
            if (parsed.Count == 0)
            {
                await RecordAsync(userId, model, startedAt, 0, 0, success: false);
                Log.LogExpandEmpty(_logger, query.Length);
                return [];
            }

            await RecordAsync(userId, model, startedAt, 0, 0, success: true);
            AiKnowledgeMetrics.QueryExpandedCount.Add(1);
            Log.LogExpanded(_logger, query.Length, parsed.Count);
            return parsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            // 单次超时（调用方未取消）：已触达模型，按失败记一行后降级为单查询
            await RecordAsync(userId, model, startedAt, 0, 0, success: false);
            Log.LogExpandFailed(_logger, ex, model.ModelKey);
            return [];
        }
        catch (Exception ex)
        {
            await RecordAsync(userId, model, startedAt, 0, 0, success: false);
            Log.LogExpandFailed(_logger, ex, model.ModelKey);
            return [];
        }
    }

    /// <summary>库级模型键 → 文本聊天模型；为空取全局默认（默认不可用时退到任一可用文本模型）。</summary>
    private async Task<AiModelDescriptor?> ResolveModelAsync(string? modelKey, CancellationToken ct)
    {
        var chatModels = (await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false))
            .Where(model => model.ModelType == AiModelTypes.Chat)
            .ToArray();
        if (chatModels.Length == 0)
        {
            Log.ModelMissing(_logger);
            return null;
        }

        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return chatModels.FirstOrDefault(candidate => candidate.IsDefault) ?? chatModels[0];
        }

        var key = modelKey.Trim();
        var matched = chatModels.FirstOrDefault(candidate =>
            string.Equals(candidate.ModelKey, key, StringComparison.Ordinal));
        if (matched is null)
        {
            Log.ModelUnavailable(_logger, key);
        }

        return matched;
    }

    /// <summary>按检索场景记一行；写失败只告警，不影响检索主流程。</summary>
    private Task RecordAsync(long userId, AiModelDescriptor model, long startedAt, int input, int output, bool success)
        => usageRecorder is null
            ? Task.CompletedTask
            : usageRecorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.Retrieval,
                startedAt, input, output, success, CancellationToken.None);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "知识库查询扩展完成（原问题 {OriginalChars} 字符 → {VariantCount} 个变体）")]
        public static partial void LogExpanded(ILogger logger, int originalChars, int variantCount);

        [LoggerMessage(Level = LogLevel.Debug, Message = "知识库查询扩展返回空输出，已降级为单查询（原问题 {OriginalChars} 字符）")]
        public static partial void LogExpandEmpty(ILogger logger, int originalChars);

        [LoggerMessage(Level = LogLevel.Warning, Message = "知识库查询扩展失败（模型 {ModelKey}），已降级为单查询")]
        public static partial void LogExpandFailed(ILogger logger, Exception exception, string modelKey);

        [LoggerMessage(Level = LogLevel.Information, Message = "没有可用的聊天模型，知识库查询扩展已跳过")]
        public static partial void ModelMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "知识库查询扩展模型「{ModelKey}」未启用，已降级为单查询")]
        public static partial void ModelUnavailable(ILogger logger, string modelKey);
    }
}
