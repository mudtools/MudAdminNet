using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Retrieval;

/// <summary>
/// Multi-Query 查询扩展实现：一次 LLM 调用产出 N 个不同视角的检索查询。
/// <para>
/// <b>指令来源</b>：平台槽位 <c>rag.query.expand</c>（保存即生效）→ 缺失/熔断时回退内置常量
/// （docs/需求说明-05-AI.md §5.1.3）。
/// </para>
/// <para>
/// <b>失败语义</b>：超时 / 异常 / 空输出一律降级为"不扩展"（<c>Expanded=false</c>），绝不抛出。
/// 唯一例外是调用方自身取消（<c>ct</c> 已取消）时随主流程终止。
/// </para>
/// <para>
/// <b>成本控制</b>：总开关 <c>Ai:Rag:QueryExpandEnabled</c> 默认关闭；变体数由
/// <c>QueryExpandMaxVariants</c> 封顶；整体受 <c>RetrievalTimeoutSeconds</c> 兜底。
/// </para>
/// </summary>
public sealed partial class LlmQueryExpander(
    IAiChatClientProvider clientProvider,
    IOptions<AiRagOptions> ragOptions,
    ILoggerFactory loggerFactory,
    IAiPromptSlotProvider? slotProvider = null) : IQueryExpander
{
    /// <summary>单个变体长度上限（字符）</summary>
    internal const int MaxVariantChars = 200;

    /// <summary>内置指令：槽位资产缺失/为空/熔断时的回退值（与 <see cref="AiPromptSlots"/> 同源）。</summary>
    private static string BuiltInInstruction => AiPromptSlots.BuiltIn(AiPromptSlots.QueryExpand);

    private readonly ILogger _logger = loggerFactory.CreateLogger<LlmQueryExpander>();

    public async Task<QueryExpandResult> ExpandAsync(QueryExpandRequest request, CancellationToken ct = default)
    {
        var query = request.Query?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            return new QueryExpandResult([], false, "empty_query");
        }

        var rag = ragOptions.Value;
        if (!rag.QueryExpandEnabled)
        {
            return new QueryExpandResult([], false, "disabled");
        }

        var maxVariants = Math.Clamp(request.MaxVariants > 0 ? request.MaxVariants : rag.QueryExpandMaxVariants,
            1, 10);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(rag.QueryExpandTimeoutSeconds, 1, 60)));

            var instruction = await ResolveInstructionAsync(slotProvider, ct);
            var agent = new ChatClientAgent(clientProvider.GetClient(request.Model), new ChatClientAgentOptions
            {
                Name = "mudadmin-query-expander",
                ChatOptions = new ChatOptions { Instructions = instruction }
            }, loggerFactory);
            var session = await agent.CreateSessionAsync(timeout.Token);
            var response = await agent.RunAsync(
                [new ChatMessage(ChatRole.User, $"<用户问题>\n{query}\n</用户问题>\n\n请输出 {maxVariants} 条。")],
                session, cancellationToken: timeout.Token);

            var variants = Parse(response.Text, query, maxVariants);
            if (variants.Count == 0)
            {
                Log.LogExpandEmpty(_logger, query.Length);
                return new QueryExpandResult([], false, "empty_output");
            }

            Log.LogExpanded(_logger, query.Length, variants.Count);
            return new QueryExpandResult(variants, true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            Log.LogExpandFailed(_logger, ex, "timeout");
            return new QueryExpandResult([], false, "timeout");
        }
        catch (Exception ex)
        {
            Log.LogExpandFailed(_logger, ex, "error");
            return new QueryExpandResult([], false, "error");
        }
    }

    /// <summary>
    /// 槽位正文 → 内置常量；槽位不可用（未注册/缺失/熔断/异常）时回退。
    /// <para>
    /// 知识模块的查询增强端口（<c>IAiKnowledgeQueryExpander</c>）必须复用本方法，
    /// 不允许第二份 prompt——否则两条链路升级必然漂移（docs/需求说明-06-AI知识库.md §4.4）。
    /// </para>
    /// </summary>
    internal static async Task<string> ResolveInstructionAsync(IAiPromptSlotProvider? slotProvider,
        CancellationToken ct)
    {
        if (slotProvider is null)
        {
            return BuiltInInstruction;
        }

        var content = await slotProvider.ResolveAsync(AiPromptSlots.QueryExpand, ct);
        return string.IsNullOrWhiteSpace(content) ? BuiltInInstruction : content;
    }

    /// <summary>逐行解析、去编号/引号、去重并排除原查询。</summary>
    internal static IReadOnlyList<string> Parse(string? raw, string originalQuery, int maxVariants)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { originalQuery };
        foreach (var line in (raw ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var text = line.Trim();
            if (text.Length == 0)
            {
                continue;
            }

            // 去掉 "1. " / "1、" / "- " 之类的行首编号与符号
            var digits = 0;
            while (digits < text.Length && char.IsAsciiDigit(text[digits]))
            {
                digits++;
            }

            if (digits > 0 && digits < text.Length && text[digits] is '.' or '、' or ')' or ':')
            {
                text = text[(digits + 1)..].Trim();
            }
            else if (text[0] is '-' or '*' or '•')
            {
                text = text[1..].Trim();
            }

            text = text.Trim('"', '\'', '`', '“', '”').Trim();
            if (text.Length < 2)
            {
                continue;
            }

            if (text.Length > MaxVariantChars)
            {
                text = text[..MaxVariantChars].Trim();
            }

            if (seen.Add(text))
            {
                result.Add(text);
                if (result.Count >= maxVariants)
                {
                    break;
                }
            }
        }

        return result;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Multi-Query 扩展完成（原问题 {OriginalChars} 字符 → {VariantCount} 个变体）")]
        public static partial void LogExpanded(ILogger logger, int originalChars, int variantCount);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Multi-Query 扩展返回空输出，已降级为单查询（原问题 {OriginalChars} 字符）")]
        public static partial void LogExpandEmpty(ILogger logger, int originalChars);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Multi-Query 扩展失败（原因 {Reason}），已降级为单查询")]
        public static partial void LogExpandFailed(ILogger logger, Exception exception, string reason);
    }
}
