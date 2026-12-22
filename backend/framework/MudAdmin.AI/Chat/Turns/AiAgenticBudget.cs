using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// Agentic 检索预算：深度档位给出轮次/墙钟/字符三维上限，最终轮次再与
/// <c>Ai:Rag:AgenticMaxRounds</c>、<c>Ai:Tools:MaxCallsPerTurn</c> 取 min（被钳制时告警）。
/// <para>纯内部调优项：档位表为代码常量，不落配置文件、不登记 manifest。</para>
/// </summary>
public sealed partial record AiAgenticBudget(
    int MaxRounds,
    TimeSpan MaxWallClock,
    int MaxRetrievedChars,
    string Depth,
    int MaxSameCall = 2)
{
    internal static AiAgenticBudget Create(string? depth, AiOptions options, ILogger logger)
    {
        var level = AiAgenticDepths.Normalize(depth);
        var (rounds, wallClock, chars) = level switch
        {
            AiAgenticDepths.Low => (4, TimeSpan.FromSeconds(30), 16_000),
            AiAgenticDepths.High => (8, TimeSpan.FromSeconds(120), 64_000),
            _ => (6, TimeSpan.FromSeconds(60), 32_000)
        };
        // 轮次是「次数」维度，与单轮工具调用上限同量纲故取 min；墙钟/字符是资源维度，不再下探
        var limit = Math.Min(options.Rag.AgenticMaxRounds, Math.Max(1, options.Tools.MaxCallsPerTurn));
        var clamped = Math.Min(rounds, Math.Max(1, limit));
        if (clamped < rounds && logger.IsEnabled(LogLevel.Warning))
        {
            Log.LogBudgetClamped(logger, level, rounds, clamped);
        }
        return new AiAgenticBudget(clamped, wallClock, chars, level);
    }

    /// <summary>轮次或字符任一耗尽即不可继续检索；墙钟由账本按 <see cref="MaxWallClock"/> 独立判定。</summary>
    public bool IsExhausted(int completedSearchCalls, int retrievedChars)
        => completedSearchCalls >= MaxRounds || retrievedChars >= MaxRetrievedChars;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Agentic 检索深度 {Depth} 的轮次上限 {Expected} 被部署/工具预算钳制为 {Actual}")]
        public static partial void LogBudgetClamped(ILogger logger, string depth, int expected, int actual);
    }
}
