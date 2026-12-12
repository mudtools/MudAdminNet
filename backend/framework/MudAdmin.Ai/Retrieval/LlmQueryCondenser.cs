using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Retrieval;

/// <summary>
/// 多轮查询改写实现：用智能体当前对话模型把追问改写为独立检索查询。
/// <para>
/// <b>指令来源</b>：平台槽位 <c>rag.query.condense</c>（提示词资产，保存即生效）→ 缺失/熔断时回退内置常量
/// （docs/需求说明-05-AI.md §5.1.3）。历史与本轮问题仍由代码以消息注入，正文只描述改写策略。
/// </para>
/// <para>
/// <b>失败语义</b>：超时 / 异常 / 拒答 / 空输出一律降级为原问题（<c>Condensed=false</c>），绝不抛出——
/// 改写是检索的增强环节，不能击穿整条对话。唯一例外是调用方自身取消（<c>ct</c> 已取消）时随主流程终止。
/// </para>
/// <para>
/// <b>成本控制</b>：历史为空、没有 user 轮、或问题已自包含（长度 ≥ 200 且无指代词）时<b>不调 LLM</b>，
/// 也不读槽位资产，直接返回原问题并给出 <c>Reason</c>。
/// </para>
/// </summary>
public sealed partial class LlmQueryCondenser(
    IAiChatClientProvider clientProvider,
    IOptions<AiRagOptions> ragOptions,
    ILoggerFactory loggerFactory,
    IAiPromptSlotProvider? slotProvider = null) : IQueryCondenser
{
    /// <summary>问题超过该长度且不含指代词时视为自包含，跳过改写</summary>
    internal const int SelfContainedChars = 200;

    /// <summary>单条历史在转写中的上限（超长截断，防止历史挤占改写预算）</summary>
    internal const int MaxTurnChars = 400;

    /// <summary>历史转写总上限</summary>
    internal const int MaxTranscriptChars = 4000;

    /// <summary>改写结果的最小有效长度（过短视为模型拒答/空输出）</summary>
    internal const int MinOutputChars = 2;

    private static readonly string[] ReferenceMarkers =
    [
        "它", "这个", "那个", "上面", "前面", "他", "她", "其", "该", "上述", "该条", "这", "那",
        "it", "this", "that", "they", "above", "them", "those"
    ];

    /// <summary>内置指令：槽位资产缺失/为空/熔断时的回退值（与 <see cref="AiPromptSlots"/> 同源）。</summary>
    private static string BuiltInInstruction => AiPromptSlots.BuiltIn(AiPromptSlots.QueryCondense);

    private readonly ILogger _logger = loggerFactory.CreateLogger<LlmQueryCondenser>();

    public async Task<QueryCondenseResult> CondenseAsync(QueryCondenseRequest request,
        CancellationToken ct = default)
    {
        var question = request.Question?.Trim() ?? string.Empty;
        if (question.Length == 0)
        {
            return new QueryCondenseResult(request.Question ?? string.Empty, false, "empty_question");
        }

        var rag = ragOptions.Value;
        if (!rag.QueryCondenseEnabled)
        {
            return new QueryCondenseResult(question, false, "disabled");
        }

        var history = request.RecentHistory ?? [];
        if (history.Count == 0)
        {
            return new QueryCondenseResult(question, false, "no_history");
        }

        if (!history.Any(turn => string.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase)))
        {
            return new QueryCondenseResult(question, false, "no_user_turn");
        }

        if (question.Length >= SelfContainedChars && !ContainsReference(question))
        {
            return new QueryCondenseResult(question, false, "self_contained");
        }

        var maxOutputChars = Math.Clamp(request.MaxOutputChars > 0
            ? request.MaxOutputChars
            : rag.QueryCondenseMaxOutputChars, 16, 2000);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(rag.QueryCondenseTimeoutSeconds, 1, 60)));

            var instruction = await ResolveInstructionAsync(ct);
            var agent = new ChatClientAgent(clientProvider.GetClient(request.Model), new ChatClientAgentOptions
            {
                Name = "mudadmin-query-condenser",
                ChatOptions = new ChatOptions { Instructions = instruction }
            }, loggerFactory);
            var session = await agent.CreateSessionAsync(timeout.Token);
            var response = await agent.RunAsync([new ChatMessage(ChatRole.User, BuildPrompt(question, history))],
                session, cancellationToken: timeout.Token);

            var cleaned = Clean(response.Text, maxOutputChars);
            if (cleaned.Length < MinOutputChars)
            {
                Log.LogEmptyOutput(_logger, question.Length);
                return new QueryCondenseResult(question, false, "empty_output");
            }

            Log.LogCondensed(_logger, question.Length, cleaned.Length);
            return new QueryCondenseResult(cleaned, true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 调用方（用户）中止：随主流程终止，不吞异常。
            throw;
        }
        catch (OperationCanceledException ex)
        {
            // 独立超时：降级为原问题，绝不击穿对话。
            Log.LogCondenseFailed(_logger, ex, "timeout");
            return new QueryCondenseResult(question, false, "timeout");
        }
        catch (Exception ex)
        {
            Log.LogCondenseFailed(_logger, ex, "error");
            return new QueryCondenseResult(question, false, "error");
        }
    }

    /// <summary>槽位正文 → 内置常量；槽位不可用（未注册/缺失/熔断/异常）时回退。</summary>
    private async Task<string> ResolveInstructionAsync(CancellationToken ct)
    {
        if (slotProvider is null)
        {
            return BuiltInInstruction;
        }

        var content = await slotProvider.ResolveAsync(AiPromptSlots.QueryCondense, ct);
        return string.IsNullOrWhiteSpace(content) ? BuiltInInstruction : content;
    }

    /// <summary>是否含指代词（命中即认为需要改写）。</summary>
    internal static bool ContainsReference(string question)
    {
        foreach (var marker in ReferenceMarkers)
        {
            // 纯 ASCII 标记按词边界匹配，避免 "it" 误命中 "within" / "limit" 之类无关词；
            // 中文标记没有词边界概念，直接子串匹配。
            if (marker.All(char.IsAsciiLetter))
            {
                if (ContainsWord(question, marker))
                {
                    return true;
                }

                continue;
            }

            if (question.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsWord(string text, string word)
    {
        var index = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            var beforeOk = index == 0 || !char.IsAsciiLetter(text[index - 1]);
            var afterIndex = index + word.Length;
            var afterOk = afterIndex >= text.Length || !char.IsAsciiLetter(text[afterIndex]);
            if (beforeOk && afterOk)
            {
                return true;
            }

            index = text.IndexOf(word, index + 1, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static string BuildPrompt(string question, IReadOnlyList<ConversationTurn> history)
    {
        var lines = new List<string>(history.Count);
        var used = 0;
        for (var index = history.Count - 1; index >= 0 && used < MaxTranscriptChars; index--)
        {
            var content = Normalize(history[index].Content, MaxTurnChars);
            var role = string.Equals(history[index].Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "助手"
                : "用户";
            var line = $"{role}：{content}";
            lines.Add(line);
            used += line.Length;
        }

        lines.Reverse();
        return $"<对话历史>\n{string.Join('\n', lines)}\n</对话历史>\n\n<本轮问题>\n{question}\n</本轮问题>";
    }

    /// <summary>输出清洗：去首尾空白与包裹引号、压成单行、截断到上限。</summary>
    internal static string Clean(string? raw, int maxOutputChars)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return string.Empty;
        }

        text = text.ReplaceLineEndings(" ").Trim();
        while (text.Length >= 2
               && ((text[0] == '"' && text[^1] == '"')
                   || (text[0] == '“' && text[^1] == '”')
                   || (text[0] == '\'' && text[^1] == '\'')
                   || (text[0] == '`' && text[^1] == '`')))
        {
            text = text[1..^1].Trim();
        }

        return text.Length <= maxOutputChars ? text : text[..maxOutputChars].Trim();
    }

    private static string Normalize(string? value, int maxChars)
    {
        var text = (value ?? string.Empty).Trim().ReplaceLineEndings(" ");
        return text.Length <= maxChars ? text : $"{text[..maxChars]}…";
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "多轮查询改写完成（原问题 {OriginalChars} 字符 → 改写 {CondensedChars} 字符）")]
        public static partial void LogCondensed(ILogger logger, int originalChars, int condensedChars);

        [LoggerMessage(Level = LogLevel.Debug, Message = "多轮查询改写返回空输出，已降级为原问题（原问题 {OriginalChars} 字符）")]
        public static partial void LogEmptyOutput(ILogger logger, int originalChars);

        [LoggerMessage(Level = LogLevel.Warning, Message = "多轮查询改写失败（原因 {Reason}），已降级为原问题")]
        public static partial void LogCondenseFailed(ILogger logger, Exception exception, string reason);
    }
}
