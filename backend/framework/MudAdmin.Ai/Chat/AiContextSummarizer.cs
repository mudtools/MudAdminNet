using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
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
/// </summary>
public sealed partial class AiContextSummarizer(
    IAiChatClientProvider clientProvider,
    ILoggerFactory loggerFactory,
    IOptionsMonitor<AiOptions> options) : IAiContextSummarizer
{
    /// <summary>送入摘要模型的对话转写上限（字符）</summary>
    internal const int MaxTranscriptChars = 8000;

    /// <summary>摘要文本上限（字符）</summary>
    internal const int MaxSummaryChars = 1200;

    /// <summary>单条消息在转写中的上限（超长截断）</summary>
    internal const int MaxMessageChars = 600;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>实例级日志器：避免日志调用参数里重复构造（CA1873）</summary>
    private readonly ILogger<AiContextSummarizer> _logger = loggerFactory.CreateLogger<AiContextSummarizer>();

    private const string Instruction =
        "你是对话摘要器。把用户提供的较早对话压缩为不超过 600 字的中文要点："
        + "保留用户的目标、已给出的结论与关键数据，省略寒暄与重复内容。只输出摘要正文，不要任何前后缀。";

    public async Task<string?> SummarizeAsync(AiModelDescriptor model, IReadOnlyList<AiChatHistoryMessage> dropped,
        CancellationToken ct = default)
    {
        if (dropped.Count == 0 || !options.CurrentValue.Rag.Compaction.Enabled)
        {
            return null;
        }

        var transcript = BuildTranscript(dropped);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);

            var agent = new ChatClientAgent(clientProvider.GetClient(model), new ChatClientAgentOptions
            {
                Name = "mudadmin-summarizer",
                ChatOptions = new ChatOptions { Instructions = Instruction }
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
            return text.Length <= MaxSummaryChars ? text : text[..MaxSummaryChars];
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
    /// <summary>生成摘要；失败返回 null（调用方回退规则拼接）</summary>
    Task<string?> SummarizeAsync(AiModelDescriptor model, IReadOnlyList<AiChatHistoryMessage> dropped,
        CancellationToken ct = default);
}
