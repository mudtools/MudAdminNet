using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Retrieval;

/// <summary>
/// 知识模块查询增强实现（docs/需求说明-06-AI知识库.md §4.4）：供召回测试等无会话链路生成检索变体。
/// <para>
/// <b>指令唯一来源</b>：直接复用 <see cref="LlmQueryExpander"/> 的槽位解析
/// （<see cref="LlmQueryExpander.ResolveInstructionAsync"/>）与结果解析（<see cref="LlmQueryExpander.Parse"/>），
/// 不复制第二套 prompt；两条链路的扩展语义因此天然一致。
/// </para>
/// <para>
/// 模型键为空时取全局默认<b>文本</b>聊天模型（预览无会话语义，不使用会话模型）；
/// 未配置 / 不支持 / 调用失败一律返回空列表，绝不抛出（调用方退化为单查询）。
/// </para>
/// <para><b>配额</b>：按 <paramref name="userId"/> 预扣并在零产出/失败时归还——预览是真实用户操作，
/// 配额必须可归属，否则用量记录失真（PRD §4.4 预览身份修复）。</para>
/// </summary>
public sealed partial class KnowledgeQueryExpander(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    IOptions<AiRagOptions> ragOptions,
    ILoggerFactory loggerFactory,
    IAiQuotaReserver? quotaReserver = null,
    IAiPromptSlotProvider? slotProvider = null) : IAiKnowledgeQueryExpander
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
        var reserved = false;
        if (quotaReserver is not null && model.DailyQuota > 0)
        {
            if (!await quotaReserver.TryReserveAsync(userId, model.ModelKey, model.DailyQuota, ct))
            {
                return [];
            }
            reserved = true;
        }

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
                if (reserved)
                {
                    await ReleaseAsync(userId, model.ModelKey);
                }
                Log.LogExpandEmpty(_logger, query.Length);
                return [];
            }

            AiKnowledgeMetrics.QueryExpandedCount.Add(1);
            Log.LogExpanded(_logger, query.Length, parsed.Count);
            return parsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (reserved)
            {
                await ReleaseAsync(userId, model.ModelKey);
            }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (reserved)
            {
                await ReleaseAsync(userId, model.ModelKey);
            }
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

    /// <summary>配额只计真正产出的调用：失败/零产出必须归还，归还失败不影响主流程。</summary>
    private async Task ReleaseAsync(long userId, string modelKey)
    {
        if (quotaReserver is null)
        {
            return;
        }

        try
        {
            await quotaReserver.ReleaseAsync(userId, modelKey, CancellationToken.None);
        }
        catch
        {
            // 归还是尽力而为：Redis 抖动不能把已经拿到的检索结果再打掉
        }
    }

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
