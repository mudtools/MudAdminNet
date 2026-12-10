using System.Globalization;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

/// <summary>
/// 超预算历史的上下文摘要器（docs/需求说明-05-AI.md）：
/// 裁剪掉的历史由 LLM 压成要点，作为一条 user 前缀消息并入本轮上下文；
/// LLM 失败/超时回退为规则拼接（用户提问要点列举），绝不因摘要失败阻断对话。
/// <para>
/// 摘要是<b>内部调用</b>：不走配额预留、不写 sys_ai_usage（避免内部调用挤占用户配额）。
/// </para>
/// <para>
/// <b>指令来源</b>：平台槽位 <c>chat.context.summary</c>（保存即生效）→ 缺失/熔断时回退内置常量；
/// 模板变量 <c>{{suggestChars}}</c> 由代码渲染为建议字数，
/// <see cref="MaxSummaryChars"/> 仍是硬截断上限（建议值 vs 硬上限，语义不合并）。
/// </para>
/// </summary>
public sealed partial class AiContextSummarizer(
    IAiChatClientProvider clientProvider,
    ILoggerFactory loggerFactory,
    IOptionsMonitor<AiOptions> options,
    IAiPromptSlotProvider? slotProvider = null) : IAiContextSummarizer
{
    /// <summary>送入摘要模型的对话转写上限（字符）</summary>
    internal const int MaxTranscriptChars = 8000;

    /// <summary>摘要文本上限（字符，硬截断）</summary>
    internal const int MaxSummaryChars = 1200;

    /// <summary>单条消息在转写中的上限（超长截断）</summary>
    internal const int MaxMessageChars = 600;

    /// <summary>模板里 <c>{{suggestChars}}</c> 的取值（建议字数，不等于硬截断上限）</summary>
    internal const int SuggestSummaryChars = 600;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>内置指令：槽位资产缺失/为空/熔断时的回退值（与 <see cref="AiPromptSlots"/> 同源）。</summary>
    private static string BuiltInInstruction => AiPromptSlots.BuiltIn(AiPromptSlots.ContextSummary);

    /// <summary>实例级日志器：避免日志调用参数里重复构造（CA1873）</summary>
    private readonly ILogger<AiContextSummarizer> _logger = loggerFactory.CreateLogger<AiContextSummarizer>();

    public async Task<string?> SummarizeAsync(AiModelDescriptor model, IReadOnlyList<AiChatHistoryMessage> dropped,
        int? maxChars = null, CancellationToken ct = default)
    {
        if (dropped.Count == 0 || !options.CurrentValue.Rag.Compaction.Enabled)
        {
            return null;
        }

        // 摘要硬上限（PRD-23 §3.2）：min(现有 1200, 调用方按预算 × SummaryMaxRatio 传入的上限)
        var effectiveMaxChars = maxChars is > 0 ? Math.Min(maxChars.Value, MaxSummaryChars) : MaxSummaryChars;
        var transcript = BuildTranscript(dropped);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);

            var instruction = await ResolveInstructionAsync(effectiveMaxChars, ct);
            var agent = new ChatClientAgent(clientProvider.GetClient(model), new ChatClientAgentOptions
            {
                Name = "mudadmin-summarizer",
                ChatOptions = new ChatOptions { Instructions = instruction }
            }, loggerFactory);
            var session = await agent.CreateSessionAsync(timeout.Token);
            var response = await agent.RunAsync([new ChatMessage(ChatRole.User, transcript)], session,
                cancellationToken: timeout.Token);
            var text = response.Text?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            Log.LogSummaryProduced(_logger, dropped.Count, text.Length);
            return text.Length <= effectiveMaxChars ? text : text[..effectiveMaxChars];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 请求被用户中止：随主流程终止，不吞异常
            throw;
        }
        catch (Exception ex)
        {
            Log.LogSummaryFailed(_logger, ex, dropped.Count);
            return null;
        }
    }

    /// <summary>槽位模板 → 内置指令，并渲染 <c>{{suggestChars}}</c>（未知变量原样保留，便于排障）。</summary>
    private async Task<string> ResolveInstructionAsync(int effectiveMaxChars, CancellationToken ct)
    {
        var template = BuiltInInstruction;
        if (slotProvider is not null)
        {
            var content = await slotProvider.ResolveAsync(AiPromptSlots.ContextSummary, ct);
            if (!string.IsNullOrWhiteSpace(content))
            {
                template = content;
            }
        }

        // 建议字数不超过本次硬上限，避免模板让模型写得比允许的更长
        var suggested = Math.Min(SuggestSummaryChars, effectiveMaxChars);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["suggestChars"] = suggested.ToString(CultureInfo.InvariantCulture)
        };
        return PromptTemplate.Render(template, values);
    }

    /// <summary>对话转写：从最新往回收集到预算上限（越近的对话越重要）</summary>
    private static string BuildTranscript(IReadOnlyList<AiChatHistoryMessage> dropped)
    {
        var lines = new List<string>(dropped.Count);
        var used = 0;
        for (var i = dropped.Count - 1; i >= 0 && used < MaxTranscriptChars; i--)
        {
            var content = Normalize(dropped[i].Content, MaxMessageChars);
            var line = $"{(string.Equals(dropped[i].Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "助手" : "用户")}：{content}";
            lines.Add(line);
            used += line.Length;
        }

        lines.Reverse();
        return string.Join('\n', lines);
    }

    private static string Normalize(string? value, int maxChars)
    {
        var text = (value ?? string.Empty).Trim().ReplaceLineEndings(" ");
        return text.Length <= maxChars ? text : $"{text[..maxChars]}…";
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "上下文摘要已生成（裁剪 {TurnCount} 条，产出 {Length} 字符）")]
        public static partial void LogSummaryProduced(ILogger logger, int turnCount, int length);

        [LoggerMessage(Level = LogLevel.Warning, Message = "上下文摘要生成失败，回退为规则拼接（裁剪 {TurnCount} 条）")]
        public static partial void LogSummaryFailed(ILogger logger, Exception exception, int turnCount);
    }
}

/// <summary>摘要端口（便于单测打桩；实现见 <see cref="AiContextSummarizer"/>）</summary>
public interface IAiContextSummarizer
{
    /// <summary>
    /// 生成摘要；失败返回 null（调用方回退规则拼接）。
    /// <paramref name="maxChars"/> 为本次允许的摘要硬上限（null 用实现内常量），最终长度取小。
    /// </summary>
    Task<string?> SummarizeAsync(AiModelDescriptor model, IReadOnlyList<AiChatHistoryMessage> dropped,
        int? maxChars = null, CancellationToken ct = default);
}
